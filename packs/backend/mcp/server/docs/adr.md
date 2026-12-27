{{~ strict = object.has_key(module_defaults, "module.ddd-depth") && module_defaults["module.ddd-depth"] == "strict"
    for chosen in modules
      if object.has_key(chosen.values, "module.ddd-depth") && chosen.values["module.ddd-depth"] == "strict"
        strict = true
      end
    end ~}}
{{~ auth = project["backend.auth"] != "none" ~}}
{{~ policies = object.has_key(project, "backend.authorization") && array.size(project["backend.authorization"]) > 0 ~}}
# MCP: server

**Status:** Accepted (generated)

## Decision

{{~ if project["backend.topology"] == "services" ~}}
The project exposes MCP tools over HTTP, through the official C# SDK (`ModelContextProtocol.AspNetCore`, streamable HTTP, stateless). Each service is its own MCP server, at `/<module>/mcp`, offering only its own module's tools; the edge hosts none and forwards `/<module>/mcp` as it does every module route{{ if auth }}, with the caller's bearer token unchanged{{ end }} (the generator's ADR-0010 and ADR-0017, amended 2026-11-18).
{{~ else ~}}
The project exposes MCP tools over HTTP at `/mcp`, through the official C# SDK (`ModelContextProtocol.AspNetCore`, streamable HTTP, stateless).
{{~ end ~}}

- **A command or query is a tool only when marked** `[McpTool("description")]` on its record. Nothing is exposed by default, and `fabric add-module` marks nothing.
{{~ if strict ~}}
- **A value object is its backing value to the client.** The converter every `IValueObject<T>` shares (`src/Kernel`) reads it, and the input schema shows the type behind it with the member's description.
{{~ end ~}}
- **A tool is its request.** Its name is `<module>_<request>` in snake case (`billing_find_invoice`), its input schema is the request record's, and a call reads the arguments into the record and sends it through `IDispatcher`, exactly as an endpoint does. The tool holds no logic: a successful `Result` comes back as JSON, a failed one as a tool error starting with the `ApiError`'s code. Arguments that do not become the request, a value the record or a value in it refuses included, are a tool error too.
{{~ if auth ~}}
- **The endpoint needs a signed-in caller**: the same bearer token and authentication as the module routes. It asks for no person, as those do, so an application's own token reaches it.
{{~ else ~}}
- **The endpoint is open**, as every route is without authentication (`backend.auth: none`): anyone who reaches the host may list and call the tools.
{{~ end ~}}
{{~ if policies ~}}
- **A tool that needs a permission names its module's policy, typed**: `[McpTool("...", Policy = BillingPolicyNames.Manage)]`, from the `<Module>PolicyNames` its Application project declares and its `<Module>Policies` registers. The SDK's authorization filters check it before the call, so a caller without it neither sees the tool in the list nor reaches the handler.
{{~ end ~}}
- **One definition of a valid tool**, `McpToolCatalog` in BuildingBlocks, serves both the host and the build: the host refuses to start on a marked request that is not a valid tool, and the architecture rule `EveryMcpToolIsValid` fails the build on the same problems. A marked record must be a command or a query, have a description and exactly one handler in its module{{ if policies }}, and name only a policy its own module registers{{ end }}.
{{~ if project["backend.topology"] == "services" ~}}
- **A tool's name is unique within its service.** Each service offers only its own module's tools, so the rule checks names per service, as each service host does at startup: two services may offer the same name.
{{~ end ~}}
- **MCP code stays out of the modules.** The attribute and the catalog live in BuildingBlocks, which references no MCP package; only the host references the SDK. A module's Application project references nothing new.
{{~ if project["backend.topology"] == "services" ~}}
- **Tests never reach an external server or model.** Each service has its own `tests/Services/<Module>/Mcp.Server.Tests` (`<Module>.Mcp.Server.Tests.csproj`, so each keeps its own coverage report), which runs that service's host in process with sample requests of its own and calls it with the SDK's client at `/<module>/mcp`. The integration tests call every service's `/<module>/mcp` through the edge.
{{~ else ~}}
- **Tests never reach an external server or model.** `tests/Mcp.Server.Tests` runs the real host in process with sample requests of its own and calls it with the SDK's client.
{{~ end ~}}

## Consequences

- What the rule cannot see: whether a description says what the tool really does; whether a request's arguments can be read from JSON (a type without a public constructor{{ if strict }} that is no `IValueObject<T>`{{ end }} fails at the call); whether a command is safe to put in a model's hands. Mark a command only when a model calling it with arguments of its own choosing is acceptable{{ if policies }}, and give it a policy when it changes something on someone's behalf{{ end }}.
- The arguments are a caller's input, often a model's: the request's own validation applies to them as to a request body. The tool adds none and skips none.
- A marked record outside a module's Application project is not found: tools come only from modules.
- Renaming a marked request renames its tool, which breaks any client that called it by name.
