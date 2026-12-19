#!/bin/sh
set -eu

destination=${1:?Supply a new artifact directory}
work=$(mktemp -d "${TMPDIR:-/tmp}/avatcado-dotnet.XXXXXXXX")
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export NUGET_PACKAGES=${NUGET_PACKAGES:-"$work/packages"}
source_feed=${AVATCADO_TEST_FEED:-https://api.nuget.org/v3/index.json}
mkdir "$destination" "$work/feed" "$work/consumer"
unset AVATCADO_API_KEY AVATCADO_BASE_URL AVATCADO_WEBHOOK_SECRET

build_project() {
    dotnet restore "$1" --source "$source_feed" --disable-parallel
    dotnet build "$1" -c Release --no-restore --disable-build-servers -m:1
}

build_project tests/Avatcado.Tests
for tfm in net10.0 net11.0; do
    dotnet "tests/Avatcado.Tests/bin/Release/$tfm/Avatcado.Tests.dll" \
        -noLogo -noColor -failSkips -failWarns -result-xml "$work/$tfm.xml"
done

build_project examples/Checkout
build_project examples/Receiver
dotnet examples/Checkout/bin/Release/net10.0/Checkout.dll > "$work/checkout.log"
printf '%s\n' Registered Unregistered Malformed Unsupported Pending Review > "$work/checkout.expected"
diff -u "$work/checkout.expected" "$work/checkout.log"
dotnet examples/Receiver/bin/Release/net10.0/Receiver.dll

build_project scripts/Verify
dotnet pack src/Avatcado -c Release --no-build --no-restore --output "$work/feed"
package="$work/feed/Avatcado.0.1.0.nupkg"
dotnet scripts/Verify/bin/Release/net10.0/Verify.dll "$package" "$work" "$work/net10.0.xml" "$work/net11.0.xml"

# Give the consumer an empty package cache and only the candidate and its runtime dependency.
cp "$NUGET_PACKAGES"/microsoft.extensions.dependencyinjection.abstractions/10.0.16/*.nupkg "$work/feed/"
cp scripts/Consumer/*.cs scripts/Consumer/*.csproj tests/fixtures/contract-v1.json "$work/consumer/"
(
    cd "$work/consumer"
    export NUGET_PACKAGES="$work/installed"
    dotnet restore Consumer.csproj --source "$work/feed" --no-http-cache
    cmp "$package" "$NUGET_PACKAGES/avatcado/0.1.0/avatcado.0.1.0.nupkg"
    dotnet build Consumer.csproj -c Release --no-restore --disable-build-servers -m:1
    for tfm in net10.0 net11.0; do
        runner="bin/Release/$tfm/Consumer.dll"
        dotnet "$runner"
        if dotnet "$runner" --gateway >"$work/missing-broker.log" 2>&1; then
            echo 'Missing broker passed the opt-in check.' >&2
            exit 1
        fi
    done
)

# Compile the documented quick start against the same installed package.
mkdir "$work/quickstart"
cp scripts/Consumer/Consumer.csproj "$work/quickstart/"
awk '/^```csharp$/ {copy=1; next} /^```$/ {copy=0} copy' README.md > "$work/quickstart/Program.cs"
(
    cd "$work/quickstart"
    export NUGET_PACKAGES="$work/installed"
    dotnet restore Consumer.csproj --source "$work/feed" --no-http-cache
    dotnet build Consumer.csproj -c Release --no-restore --disable-build-servers -m:1
    printf '%s\n' Registered Unregistered Pending > expected.txt
    for tfm in net10.0 net11.0; do
        dotnet "bin/Release/$tfm/Consumer.dll" > actual.txt
        diff -u expected.txt actual.txt
    done
)

cp "$package" "$destination/"
echo "Verified installed package in $work/consumer."
