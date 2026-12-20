# Xtate.IoC

[![NuGet](https://img.shields.io/nuget/v/Xtate.IoC.svg)](https://www.nuget.org/packages/Xtate.IoC)
[![CodeQL](https://github.com/TSSArt/Xtate.IoC/actions/workflows/codeql.yml/badge.svg)](https://github.com/TSSArt/Xtate.IoC/actions/workflows/codeql.yml)
[![License: AGPL-3.0-or-later](https://img.shields.io/badge/license-AGPL--3.0--or--later-blue.svg)](LICENSE)

A modern, async-first, attribute-light Inversion of Control (IoC) / Dependency Injection (DI) container for .NET with explicit lifetime semantics, argument-aware service resolution, rich decorator and factory patterns, and fine‑grained disposal tracking. See the supported frameworks below.

## Table of Contents
- Motivation
- Key Features
- Supported Frameworks
- Installation
- Quick Start
- Examples
- Core Concepts
- Service Registration API Overview
- Lifetimes & Ownership Model
- Generic / Argumented Services (`Type + TArg`)
- Decorators
- Factories
- Modules
- Scopes
- Asynchronous Initialization & Disposal
- Forwarding & Constants
- Comparison with Microsoft.Extensions.DependencyInjection
- Performance Notes
- Extensibility Points
- Error Handling
- Testing
- Roadmap / Ideas
- Contributing
- License

## Motivation
`Xtate.IoC` is built for scenarios requiring:
- Asynchronous factories and initialization flows without forcing `Task.Run` wrappers.
- Precise resource ownership & deterministic disposal (including async disposal).
- Argument-sensitive service resolution (e.g. resolve the same service type with different contextual arguments).
- Efficient decorator chains with minimal overhead.
- Lightweight module system without reflection scanning.
- Ability to share (singleton / scoped) objects or create forwarding proxies.

## Key Features
- Async + sync factory support equally first-class.
- Distinct ownership semantics: internal vs external (no double disposal).
- Rich registration DSL via extension methods (e.g. `AddType<T>()`, `AddSharedImplementation<T>()`, `AddDecorator<T>()`).
- Decorators work for all lifetimes (transient, scoped, singleton) and with argument tuples.
- Argument-aware service keys: service identity includes optional argument type allowing contextual resolution.
- Forwarding registrations for constants or computed delegations.
- Module system (`AddModule<TModule>()`) to bundle registrations.
- Explicit scoping via `IServiceScopeFactory` / `CreateScope` with optional additional service overlay.
- Async initialization integration (`IInitializationHandler`).
- Fine-grained disposal tracking (`ObjectsBin`, `SharedObjectsBin`).
- AGPL-licensed with transparent source.

## Supported Frameworks
| Target | Notes |
|--------|-------|
| net11.0 / net10.0 | Full feature set |
| netstandard2.0 | Compatibility layer; async interfaces via packages |
| net472 | .NET Framework support; async interfaces via packages |

## Installation
NuGet:
```
dotnet add package Xtate.IoC
```
Minimal dependencies (analyzers & shared content internalized).

## Quick Start
```csharp
using Xtate.IoC;

await using var container = Container.Create(services =>
{
    services.AddImplementation<MyService>().For<IMyService>();                                // Transient
    services.AddSharedType<MyRepository>(SharedWithin.Container); // Singleton
});

var service = await container.GetRequiredService<IMyService>(); // Resolves transient instance

public interface IMyService { }
public sealed class MyService : IMyService { public required MyRepository Repository { get; init; } }
public sealed class MyRepository { }
```
Use `Container.Create<TModule>()` to load a module class implementing `IModule`.

## Examples
A broad set of runnable usage examples (covering registration patterns, scopes, factories, decorators, async flows, disposal semantics, argumented services, etc.) is maintained inside the test project. Browse them here:

- Full examples directory: https://github.com/TSSArt/Xtate.IoC/tree/main/test/Xtate.IoC.Test/Examples

These files double as documentation-by-execution and provide concrete scenarios beyond the Quick Start.

### Requesting an existing service

```csharp
var worker = await provider.GetServiceIfCreated<Worker>();
var cached = provider.GetServiceIfCreatedSync<Worker>();
```

Both methods read a cached scoped or singleton instance without starting or waiting for its factory.
Aliases registered with `AddSharedImplementation` or `AddSharedImplementationSync` share one implementation.
Each alias caches its own result after its first successful resolution with the given arguments.
If `IfNotRegistered` skips the implementation registration, new aliases forward to the existing implementation
without caching a result of their own.

```csharp
services.AddSharedImplementation<Worker>(SharedWithin.Scope).For<IWorker>().For<IReporter>();
// After building the provider:
var worker = await provider.GetRequiredService<IWorker>();
var cached = await provider.GetServiceIfCreated<IWorker>(); // Same instance as worker.
var reporter = await provider.GetServiceIfCreated<IReporter>(); // null until IReporter is resolved.
```

Lookups return null for an incomplete or unsuccessful factory, a disposed scope, transient services,
`AddForwarding` delegates and constants. With `AddSharedFactory`, the product needs its own shared lifetime
on `.For<TService>(...)`. Use the same arguments as the original request. These methods support reference types.

A cache hit follows the requesting scope's normal initialization rules on every call. The async method awaits
initialization and propagates failures. The sync method throws `DependencyInjectionException` if the instance
requires async initialization, even if a previous request initialized it. Calling the async method from the
same service's initializer can cause it to wait for itself. Registered entries still report service request events,
even on a cache miss. Keep the scope alive throughout the request and while using its result.

## Core Concepts
- `ServiceCollection`: Mutable registration list.
- `ServiceEntry`: Single registration metadata (key, factory, scope).
- `ServiceProvider`: Resolution engine + disposal root.
- `Container`: Sealed root provider with convenience `Create` overloads.
- `ObjectsBin`: Track owned instances.

## Service Registration API Overview
Registration extension methods (grouped by intent):
- Type / Implementation: `AddType<T>()`, `AddImplementation<T>()` (both produce service instances of `T`).
- Shared (scoped/singleton): `AddSharedType<T>(SharedWithin.Scope|Container)`.
- Decorators: `AddDecorator<T>()`, `AddSharedDecorator<T>(...)`, `AddTransientDecorator<T>(...)`.
- Factories: `AddFactory<T>()` returning a delegate provider.
- Forwarding: `AddForwarding<T>(() => existing)` or `AddConstant<T>(value)`.
- Explicit lifetimes: transient vs shared (scoped / container).
Each method has sync and async variants (`AddTypeSync`, `AddSharedTypeSync`, etc.).

### Registration options

- `Option.IfNotRegistered` skips a registration when `IsRegistered` finds a matching service and argument signature in the collection or a parent scope.
- `Option.DoNotDispose` leaves disposal to the caller. Shared services retain their scoped or singleton lifetime.
- Constants and forwarding registrations accept `IfNotRegistered`. Their instances already have an external owner.
- With `AddImplementation<T>(option)`, options apply to the implementation shared by its aliases. Pass `IfNotRegistered` to `.For<TService>()` to guard an individual alias.
- With `AddFactory<T>(option)`, options apply to the factory object. The options on `.For<TService>()` apply independently to its product.
- A `Sync` alias or factory product requires a synchronously resolvable implementation or factory, including when `IfNotRegistered` retains an earlier registration.

## Lifetimes & Ownership Model
Public enum `InstanceScope` drives behavior:
- `Transient`: New instance per resolution, tracked for disposal in current provider.
- `Scoped` / `ScopedExternal`: Instance shared within a scope, owned vs externally owned.
- `Singleton` / `SingletonExternal`: Shared across container lifetime, owned vs externally owned. The instance takes its
  dependencies from the provider it is registered in, whichever scope asks for it first: a service registered only in a
  child scope is not available to it.
- `Forwarding`: Delegates to another source or returns a constant; no new ownership.
External variants avoid disposing instances the container did not create.

## Generic / Argumented Services
Service identity may include an argument type (`TArg`). APIs have forms like `AddType<T, TArg>()` allowing resolution with contextual argument data. Under the hood, `TypeKey.ServiceKey<T, TArg>()` differentiates them.
Tuple arguments (`(TArg1, TArg2)`) are supported via helper overloads.

`IsRegistered` checks registration signatures without creating services or validating their dependencies.
For a concrete request, a generic registration can match through `Any` or a custom `IStub`.
A request that itself contains placeholders requires the same pattern. For example, registering `Log<Order>` first leaves room for `Log<Any>`.

```csharp
services.AddType<Log<Any>>();
services.IsRegistered<Log<Order>>();      // true
services.IsRegistered<Log<Order>, int>(); // false
services.AddType<Log<Order>>(Option.IfNotRegistered); // skipped
```

Fragment inside a registration/resolution method; assumes a `Renderer(RenderSettings)` constructor and local `services`, `sp`, and `settings`:
```csharp
services.AddTypeSync<Renderer, RenderSettings>();
var renderer = sp.GetRequiredServiceSync<Renderer, RenderSettings>(settings);
```

## Decorators
Decorators wrap existing implementations in a chain. Order of registration determines wrapping sequence (last added executes outermost). Async and sync delegates supported. This registration fragment assumes a registered `IMyLogic` implementation and decorators accepting `IMyLogic`:
```csharp
services.AddDecorator<LoggingLogic>().For<IMyLogic>();
services.AddDecorator<CachingLogic>().For<IMyLogic>();
// Resolution order: CachingLogic -> LoggingLogic -> Core Implementation
```
Decorators respect target lifetime; a shared decorator over a singleton yields one decorated chain instance.
A singleton decorator resolves the service it wraps through the provider where the decorator was registered, even when a child scope requests it first.

## Factories
`GetServices<T>()` and `GetServicesSync<T>()` return lazy enumerations: service creation starts on MoveNextAsync/MoveNext, so no zero-argument Func wrapper is needed. IEnumerable<T> and IAsyncEnumerable<T> can be injected directly.

`AddFactory<T>()` exposes a factory abstraction allowing on-demand creation while preserving container construction semantics and disposal tracking.

## Modules
Derive from `Module` (which implements `IModule`). This fragment assumes application types `ConfigProvider` and `Worker`:
```csharp
class CoreModule : Module
{
    protected override void AddServices()
    {
        Services.AddSharedType<ConfigProvider>(SharedWithin.Container);
        Services.AddType<Worker>();
    }
}

await using var container = Container.Create<CoreModule>();
```
Modules auto-register themselves as `IModule` (once) via `AddModule<TModule>()`.

## Scopes
Create nested scopes via `IServiceScopeFactory` (fragment assuming application classes `Context` and `RequestHandler`):
```csharp
await using var container = Container.Create(s => s.AddSharedTypeSync<Context>(SharedWithin.Scope));
var serviceScopeFactory = await container.GetRequiredService<IServiceScopeFactory>();
await using var scope = serviceScopeFactory.CreateScope(scopeServices =>
{
    scopeServices.AddType<RequestHandler>();
});
var handler = await scope.ServiceProvider.GetService<RequestHandler>();
```
Scope overlay services can add or decorate without mutating parent.
Both scope creation overloads resolve the initialization handler and diagnostic actions for the child provider.

## Asynchronous Initialization & Disposal
Async factories (`Func<IServiceProvider, TArg, ValueTask<T>>`) supported everywhere. Disposal is async-aware (`IAsyncDisposable` respected). `IInitializationHandler` may perform container-level initialization steps.

`AsyncInit` runs once and caches failure or cancellation for every current and later caller. Failed initialization never exposes a value. Owned instances already returned by a factory remain tracked for provider cleanup even if initialization fails.

A bin stops at its first disposer failure. Provider cleanup still releases the shared reference and attempts subsequent cleanup phases; the latest exception wins. Use `await using` or await `DisposeAsync()` to finish asynchronous cleanup. Synchronous `Dispose()` retains its nonblocking behavior for incomplete async-only disposers.

Concurrent resolution is supported after registration. Disposal does not wait for in-flight factories or service use. Registration lookup remains available after disposal; service use and scope creation must be coordinated with disposal. Existing child scopes may outlive their parent. See the [lifecycle and failure contract](docs/lifecycle.md) for the supported operation matrix and race behavior.

## Forwarding & Constants
Forwarding allows exposing existing provider values without new lifetime ownership (registration fragment assuming `AppVersion`, `IRuntimeEnv`, and a registered `RuntimeEnv : IRuntimeEnv`):
```csharp
services.AddConstant(new AppVersion("1.2.3"));
services.AddForwarding<IRuntimeEnv>(async sp => await sp.GetRequiredService<RuntimeEnv>()); // adapter
```

## Comparison with Microsoft.Extensions.DependencyInjection
| Aspect | Xtate.IoC | MS.DI |
|--------|-----------|-------|
| Async factories | Native ValueTask & overload symmetry | Requires manual `Task` patterns |
| Argumented resolution | Built-in typed argument key | Typically manual factories | 
| Decorator pattern | First-class chain semantics | External libs / manual | 
| Ownership tracking | Explicit bins per scope | Implicit; dispose root only | 
| External vs owned | Separate scopes (`ScopedExternal`, etc.) | Not distinguished | 
| Module abstraction | Simple `IModule` contract | Extension methods / custom | 
| Forwarding constants | Dedicated `AddConstant` | `AddSingleton(value)` (owned) |
| Licensing | AGPLv3 | MIT |

## Performance Notes
- Avoid heavy decorators on hot paths; prefer minimal wrappers.
- Use sync registrations (`*Sync`) when no async work occurs to eliminate state machine overhead.
- Minimize scope depth; disposal cost is proportional to owned object count.
- Argumented generic keys cache resolved chains; repeated argument usage benefits from internal caching.

## Extensibility Points
- Implement custom `IModule` collections.
- Provide `IServiceProviderActions` to inspect registration data (see internal calls in `ServiceProvider`).
- Extend via factories returning higher-order delegates (`DelegateFactory`).

## Error Handling
- Required resolution of a missing service throws `MissedServiceException`; optional resolution returns the generic default value.
- Lifetime violations or invalid options throw `DependencyInjectionException` variants.
- Disposal after use guarded by `ObjectDisposedException.ThrowIf` calls.
- A throwing Error callback replaces the exception being reported; the latest exception wins.

## Testing
For tests, construct minimal `ServiceCollection`, then `new ServiceProvider(services)` or use `Container.Create(...)`. Register fakes via `AddTransient` / `AddConstant`.

## Roadmap / Ideas
- Source generators for module auto-discovery (opt-in).
- Diagnostics hooks for resolution tracing.
- Benchmark suite publishing.
- Optional integration layer for `IHostedService` style apps.

Repository [conventions](docs/project/consistency/CONVENTIONS.md) and the [consistency TODO](docs/project/consistency/TODO.md) describe current review policies and verification status.

## Contributing
1. Fork the repository.
2. Create feature branch.
3. Add tests (target latest framework if feature-specific).
4. Ensure build passes with warnings treated as errors.
5. Submit PR with concise description.
By contributing you agree to license your changes under AGPLv3.

## License
GNU Affero General Public License v3. See `LICENSE` file.
If AGPL is unsuitable for your closed-network use case, contact the author for alternative licensing.

## Attribution
Copyright © 2019-2025 Sergii Artemenko.
Project site: https://xtate.net/

## Disclaimer
Provided "AS IS" without warranty; evaluate suitability before production use.
