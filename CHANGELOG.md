# Changelog

## Unreleased

## 0.1.0

- Added 14 asynchronous operations for VAT, GST, EORI, rates, batches and webhooks.
- Added separate typed registration and failure results, rate metadata and raw response access.
- Added local syntax checks, signed callback verification, dependency injection and offline testing.
- Added bounded retries, cancellation and clean .NET 10 and 11 consumer checks.
- Added normalized VAT and EORI outputs for comparing returned identities.
- Derived the delivery cursor from the last ID and rejected incomplete batches, contradictory job states and ambiguous retry signals.
