{{~ strict = object.has_key(module_defaults, "module.ddd-depth") && module_defaults["module.ddd-depth"] == "strict"
    for chosen in modules
      if object.has_key(chosen.values, "module.ddd-depth") && chosen.values["module.ddd-depth"] == "strict"
        strict = true
      end
    end ~}}
{{~ client = array.contains project["backend.mcp"] "client" ~}}
# LLM agents: Microsoft Agent Framework

**Status:** Accepted (generated)

## Decision

The project builds agents with Microsoft Agent Framework (`Microsoft.Agents.AI`, by Microsoft) on its one `IChatClient`, whichever provider the project chose: an agent pursues a goal over several steps, calling tools the model chooses, until it can answer.

- **An agent lives in a module's Application project**, as a class that creates it (`model.AsAIAgent(instructions: ..., tools: [...])`) from the `IChatClient` and the `IDispatcher` it is given. The Application projects reference the framework; no other project does.
- **A command or query runs an agent.** Its handler creates the agent and runs it; an endpoint, a consumer or a background job sends that command or query through `IDispatcher` and never runs an agent itself.
- **An agent's tools are its module's use cases**, made with `DispatcherTool.For<TRequest>(dispatcher, "description")` (BuildingBlocks): the tool is named after the request in snake case (`find_invoice`), its input schema is the request record's, and a call reads the model's arguments into the record and sends it through `IDispatcher`, exactly as an endpoint does. A successful `Result` reaches the model as JSON, a failed one as text starting with the `ApiError`'s code; arguments that do not fit the record never reach the handler: the model is told why, whether the JSON does not match, a type in the record has no constructor JSON can call, or a constructor refuses the value.
- **A tool requires what its use case's endpoint requires.** An endpoint names the command or query it sends with `.Sends<TRequest>()` (BuildingBlocks), where its policy is already declared. At every call the tool finds the endpoints that send its request in the host's endpoint table and checks the signed-in caller of the HTTP request the agent runs in against all of them: their policies, sign-in alone where that is all they require, nothing where they allow anyone. A caller who would be refused by an endpoint is refused through the agent, before dispatch; the model is told `Refused: ...` and the run goes on. {{ if project["backend.auth"] != "none" }}An application's own token is refused the same way, since a module's route refuses it, unless every endpoint that sends the request is marked `.AllowApplications()` (software-fabric#1061). {{ end }}A tool whose request no endpoint sends is refused, and the architecture rule `EveryAgentToolRequestHasAnEndpoint` fails the build for it. Authorization stays a module policy, declared once (owner's decision on #606, 2026-11-12).
{{~ if project["backend.auth"] == "none" ~}}
- **Without authentication** no endpoint requires anything, so an agent run outside an HTTP request (in a consumer or a background job) calls its tools without a check.
{{~ else ~}}
- **An agent run outside an HTTP request** (in a consumer or a background job) has no signed-in caller, and every tool refuses it: there is no one to check the endpoints' requirements against, so it fails closed.
{{~ end ~}}
{{~ if strict ~}}
- **A value object is its backing value to the model.** The converter every `IValueObject<T>` shares (`src/Kernel`) reads it, and the schema shows the type behind it (`{"type": "string", "format": "uuid"}` for an identifier) with the member's description; a value `From` refuses is told to the model before dispatch.
{{~ end ~}}
- **A paged query can be a tool.** The Kernel's `Page` and `PageSize` are whole numbers in a tool's schema and arguments (`{"type": "integer", "minimum": 1, "maximum": ...}`), read through their `TryFrom` as a list endpoint reads `?page=` and `?pageSize=`; a value out of bounds is refused before dispatch, naming the bounds.
{{~ if project["backend.absence"] == "option" ~}}
- **An `Option<T>` argument is required and may be null.** Its schema is `anyOf: [<T's schema>, {"type": "null"}]`; `null` means None, even when the constructor parameter has a default, and a call that leaves the argument out is refused before dispatch, telling the model which argument is missing. A request with an `Option` inside a collection or dictionary (`IReadOnlyList<Option<int>>`, `Dictionary<string, Option<T>>`) cannot be a tool: no schema describes it, so `DispatcherTool.For` refuses it and the architecture rule `EveryAgentToolRequestIsValid` fails the build, naming the request and the property.
{{~ else ~}}
- **A nullable argument without a default is required and may be null.** A tool's arguments are read with the record's nullable annotations and required constructor parameters respected: `string? note` must be present and may be `null`, a `null` where the record allows none is refused, and only a parameter with a default (`string? note = null`) may be left out. A call that leaves a required argument out is refused before dispatch, and the model is told the arguments do not fit.
- **An `Option<T>` of code moved from `option` still works as an argument and in an answer,** until fabric 0.14.0 removes the type: as on `option`, it is required, its schema is `anyOf: [<T's schema>, {"type": "null"}]`, `null` means None, and a request that holds one inside a collection or dictionary cannot be a tool.
{{~ end ~}}
- **Several agents work together through use cases.** An agent that needs another calls the command or query that runs it, as a tool; there is no agent-as-a-tool shortcut around the dispatcher. Graph workflows (`Microsoft.Agents.AI.Workflows`) are not part of this choice.
{{~ if client ~}}
- **An agent can be given the declared MCP servers' tools**, from `IAgentMcpTools.ToolsAsync(allow, ...)` (BuildingBlocks), next to its own use cases. Every call the model asks for is checked by `allow` before it reaches the server, as with `UseMcpTools`.
{{~ end ~}}
- **Tests never call a real model.** `tests/Fakes/ToolCallingChatClient.cs` stands in for it and asks for a tool call; `tests/Agents.Tests` runs a sample agent through a query and the dispatcher with it. `tests/Fakes/AgentCaller.cs` is the HTTP request a test runs a tool in, with the endpoints that send its requests; where modules have policies it registers those of every module whose Api project the test project references, as the host does, so a module's test names the module's own policy (#637).

## Consequences

- An architecture rule fails the build when a module's Domain, Infrastructure or Api, or the BuildingBlocks, reference Microsoft Agent Framework: an agent created or run there, an endpoint's included. It cannot see which command or query runs an agent.
- A second rule fails the build when a module makes a tool other than with `DispatcherTool.For`: a type of its own deriving from `AITool`, `new` on one, or a method returning one, such as `AIFunctionFactory.Create` or an agent's `AsAIFunction`. It cannot see a tool made by reflection, nor whether a tool's description says what the use case really does.
- A third rule fails the build for a request made a tool that no endpoint marks with `.Sends<TRequest>()`, reading the host's endpoints in Development and in Production{{ if project["backend.topology"] == "services" }}; with `backend.topology: services` it starts every service host and requires that endpoint in the service host of the request's own module, `src/Services/<Module>/Host`{{ end }}. It cannot see whether the marked endpoint really sends that request, nor a tool made by reflection.
- The tool reads the caller from the ambient HTTP request (`IHttpContextAccessor`, which the host registers), so an agent must run inside the request that asked for it; streaming its answer back through that request, as an endpoint does, keeps it there.
- The model chooses the tools and their arguments: they are untrusted input. Give an agent only use cases a model may call with arguments of its own choosing; a command that changes something on someone's behalf needs its handler's own checks, as for any request.
- An agent's answer is the model's output, untrusted input like any other: parse it into a typed shape before acting on it, and never execute it or put it into SQL or markup.
- Every step of an agent is a model request: it costs money and sends its content, the tools' results included, to the provider.
