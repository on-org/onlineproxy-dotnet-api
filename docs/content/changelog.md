---
title: Changelog
description: Release notes of OnlineProxy.Api.
navigation:
  order: 6
---

The full history is in [CHANGELOG.md](https://github.com/on-org/onlineproxy-dotnet-api/blob/main/CHANGELOG.md).

## 1.0.0

First release of the C# / .NET SDK for the OnlineProxy API, on the same contract as the other OnlineProxy SDKs (the JS SDK 2.0.0 is the reference).

- `OnlineProxyClient` with four sections: `Client` (Client API), `Sale`, `Orders`, `Account` — the whole buyer API. Async methods with `CancellationToken`; `netstandard2.0` and `net8.0` (.NET Framework 4.6.2+, .NET 6+, Unity/Mono).
- The token is sent as a Bearer header, never in the URL; injectable `ITransport` (your own `HttpClient`).
- Money stays a decimal string; models follow the OpenAPI specs.
- Typed exceptions by HTTP status: `ApiException`, `AuthException`, `BannedException`, `NotFoundException`, `ValidationException`, `RateLimitException` (`RetryAfter`), `TransportException`.
- `MockOnlineProxy`: an offline fake of the API for your tests — see [Testing](/testing).
