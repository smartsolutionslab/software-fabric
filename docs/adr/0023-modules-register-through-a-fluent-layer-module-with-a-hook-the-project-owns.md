# ADR-0023: Modules register through a fluent `<Module><Layer>Module` with a hook the project owns

**Status:** Accepted (owner, 2026-12-09, on #922: the proposal accepted as written).
**Date:** 2026-12-09

## Context

ADR-0005 has each module expose one `IModule`, which the host finds by assembly scan. The base writes it as
`<Module>Module` in the module's Api project, and its `AddServices` was one line:
`services.AddModuleInfrastructure<BillingModule>(configuration)`, a generic method in BuildingBlocks into which every
pack that needs something per module put a statement (the slot `modules.infrastructure`).

A module's own services had nowhere to go but that generated file. Projects added lines beside the template's line,
statement by statement or chained, so every template change to the file was a merge conflict on upgrade (ADR-0016),
and a registration read nothing like a module: the conventions were hidden in a generic method in BuildingBlocks.
pharma-training found six modules in both shapes (its `docs/plans/fabric-alignment.md`, D4).

## Decision

**Per module and layer, the base writes a `public static partial class <Module><Layer>Module`** in the root of that
layer's project, in the layer's namespace (`<namespace>.Modules.Billing.Application`), for the Application, the
Infrastructure and the Api layers. The Domain has none: it registers nothing (it references neither DI nor
BuildingBlocks' registration code).

- Its extension block over `IServiceCollection` holds `Add<Module><Layer>()`, `AddBillingInfrastructure(IConfiguration
  configuration)` for the Infrastructure. It chains the conventions that read that layer's assembly and then calls
  the hook, `static partial void AddOwnServices(IServiceCollection services)`, which for the Infrastructure also takes
  the configuration.
- **`<Module>Module : IModule` chains the layers:**
  `services.AddBillingApplication().AddBillingInfrastructure(configuration).AddBillingApi()`.
- **The project's registrations go into a file it owns,** `<Module><Layer>Module.Services.cs` beside the generated
  one, which implements the hook as one fluent chain:

  ```csharp
  public static partial class BillingInfrastructureModule
  {
      static partial void AddOwnServices(
          IServiceCollection services,
          IConfiguration configuration) =>
          services
              .AddOptions<PaymentOptions>().Bind(configuration.GetSection("Payments")).ValidateOnStart().Services
              .AddSingleton<IPaymentGateway, PaymentGateway>();
  }
  ```

  The file is in neither the base nor theirs of an upgrade, so no upgrade touches it. A module without services of
  its own has no such file, and the compiler drops the call to the unimplemented partial method.
- **Discovery stays by convention:** handlers, stores and the rest are still found by assembly scan, so a new use
  case edits no list. Endpoints keep calling `IDispatcher`.

**Which layer chains which convention** follows the assembly the convention reads:

| Layer | Conventions (the pack that brings each) |
| --- | --- |
| Application | command and query handlers (`backend.mediator`), domain-event reactions (`module.style.ddd`), agent conversations (`frontend.agent-ui.ag-ui`) |
| Infrastructure | the DbContext and the stores over it (`backend.data-access.ef-core`), the unit of work (`backend.bus.library.wolverine`, `backend.bus.transport.none`), the event store and its stores (`module.event-store.*`), the read connection (`backend.data-access.reads.dapper`) |
| Api | the module APIs (`module.communication.contract-interface`), the module's policies (with authorization choices) |

**The conventions take the layer's type.** They were generic over the module, `AddModuleHandlers<TModule>() where
TModule : IModule`; a layer's project cannot name the Api's `IModule`, and a static class cannot be a type argument.
Each now takes any type of the module, `AddModuleHandlers(Type module)`, and the layer passes its own
(`typeof(BillingApplicationModule)`); `ModuleAssemblies.Of(Type, layer)` finds a sibling layer's assembly from it as
it did from the `IModule`. `AddModuleInfrastructure<TModule>` and `src/BuildingBlocks/Modules/ModuleInfrastructure.cs`
are removed.

**Slots.** The slot `modules.infrastructure`, statements generic over `TModule`, becomes three slots, one per layer:
`modules.application`, `modules.infrastructure` and `modules.api`. Each contribution is one link of the layer's
chain, `.AddModuleHandlers(Layer)`, where `Layer` is the layer class's own type; the Infrastructure's links may use
`configuration`. Slots render once per project, so a link names nothing of a module.

### The questions the proposal left to this ADR

- **StyleCop SA1649 accepts `<Type>.Services.cs`.** A generated project builds in Release, with its analyzers as
  errors, with `BillingApplicationModule.Services.cs` beside `BillingApplicationModule.cs` (tried with the SDK and the
  StyleCop version the base pins, and tested in `ModuleRegistrationTests`). The hook file keeps that name.
- **The extension-block rule and `partial` classes.** The generator has no rule on how extension members are
  declared; the rule pharma-training follows is its own (its ADR 0057). The extension member is in the generated half,
  declared in an extension block; the project's half holds only the partial method, which is not an extension
  member, so such a rule has nothing to find in it.
- **`EveryModuleServiceIsRegisteredOnce` keeps guarding duplicates.** It registers a module's services through its
  `IModule`, as the host does, which now runs every layer and its hook: a hook that registers a store the convention
  already registers fails it, naming both registrations.

## Consequences

- A template change to a layer's conventions changes only generated files, which the project does not edit, so it
  merges without conflict; a test upgrades a project that implements a hook across a changed convention chain
  (ADR-0016 D6).
- The registrations read as the module's: three named types and one chain in `<Module>Module`, instead of a generic
  method in BuildingBlocks.
- A project generated before this ADR that added lines to `<Module>Module.cs` gets a conflict there once, on the
  upgrade that brings the layers: the resolution keeps the generated chain and moves its lines into the hook file of
  the layer that holds the registered types.
- A pack that registers something per module contributes a link to the slot of the layer whose assembly its
  convention reads, and its convention takes `Type module`.
- `AGENTS.md` says where a module's own registrations go.
