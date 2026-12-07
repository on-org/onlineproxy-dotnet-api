# Changelog

## 1.0.0

First release of the C# / .NET SDK for the OnlineProxy API, on the same contract as the other OnlineProxy SDKs (the JS SDK 2.0.0 is the reference). NuGet package `OnlineProxy.Api`. Ported from `onlinesim-dotnet-api` (tooling, CI, packaging, docs site, mock and test structure).

### Added

- `OnlineProxyClient` (`ApiKey`, `BaseUrl` default `https://onlineproxy.io/api/`, `Lang`, `Timeout`, `Transport`) with the sections `Client`, `Sale`, `Orders`, `Account`. Every method is async (`Task<T>`), takes a `CancellationToken`, and awaits with `ConfigureAwait(false)`.
- Targets `netstandard2.0` and `net8.0`: .NET Framework 4.6.2+, .NET 6/8/9+, Unity/Mono. The only dependency is `System.Text.Json`, for `netstandard2.0` only.
- The token is sent as `Authorization: Bearer <token>`, never in the URL; `Accept: application/json` and `User-Agent: onlineproxy-dotnet-api/1.0.0` on every request; `lang` only when set. Filter lists as `key[]`, offer filters as `filters[key][]`, booleans as `1`/`0`, unset parameters omitted.
- `Client`: `BalanceAsync`, `FiltersAsync`, `TariffsAsync`, `OrderAsync`, `ProxiesAsync`, `ProxyAsync`, `UpdateProxyAsync`, `RotateCityAsync`, `FingerprintProfilesAsync`, `SetFingerprintAsync`, `RotateAsync` (token or `rotate_ip_url`, no `Authorization`).
- `Sale`: `CatalogAsync`, `CountriesAsync` (no token), `PoolsAsync`, `OfferAsync`, `OrderManyAsync`, `BatchOrderAsync`, `SubscribeAsync`, `DeferredOrdersAsync`, `CreateDeferredOrderAsync`.
- `Orders`: `ListAsync` (the whole paginator), `UpdateAsync` (`UpdateOrderParams`, an explicit `ProlongPeriod = null` turns auto-renewal off), `RotateAsync`, `CredentialsAsync`, `ExternalIpAsync`, `VpnConfigAsync` (content type, file name, bytes), `ChangeProtocolAsync`, `RecoverAsync`, `RecoveryAsync`, `FeedbackAsync`.
- `Account`: `PaymentAsync`, `CheckBalanceAsync`, `PeriodsAsync`, `FeeAsync`.
- Money stays a decimal `string`, dates ISO-8601 strings; the `data` wrapper is removed (except `Orders.ListAsync`); `FiltersAsync` lists sent as numeric-key objects become lists; an empty `[]` for an object (`changes`, `replace_changes`) reads as an empty object.
- Exceptions by HTTP status: `OnlineProxyException` → `ApiException` (`Status`, `Message`, `Errors`, `Body`) → `AuthException` (401/403), `BannedException` (456), `NotFoundException` (404), `ValidationException` (422), `RateLimitException` (429, `RetryAfter`); `TransportException` (`Status`, `Body`) for network errors, timeouts and non-JSON bodies. An HTTP 200 `{"error": …}` billing answer is an `ApiException` with status 200.
- `MockOnlineProxy`: a built-in, in-process fake of the OnlineProxy API for testing integrations offline — no network, token or money; time moves only with `AdvanceClock`. `mock.Client()` returns a normal `OnlineProxyClient` wired to it (`mock.Transport` is the fake `ITransport`). Control: `SetBalance`, `Balance`, `AddOffer`, `SetStock`, `AdvanceClock`, `Expire`, `FailNext`, `FailNextTransport`, `Orders`, `Requests`, `Reset`. See the [testing guide](https://on-org.github.io/onlineproxy-dotnet-api/testing).
- Package: Source Link, deterministic build, symbol package (`.snupkg`), package validation, XML docs.
- Offline xUnit suite (fake transport with the captured answers, mock tests through the real client, docs examples compiled against the SDK), opt-in integration test against a local backend, CI on Ubuntu and Windows with the .NET 8 and the latest SDK, smoke test of the packed `.nupkg`, documentation site (Nuxt Content).
