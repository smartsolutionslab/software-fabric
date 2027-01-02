using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// An architecture rule whose own filter no longer matches anything passes like one that finds nothing wrong. So a rule
/// carries a probe, an example that breaks it, and the generated tests name each rule that does not report its own
/// (#1075).
/// </summary>
public sealed partial class RuleProbesTests
{
    private const string Tests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Rules = "tests/Architecture.Tests/Rules";

    /// <summary>What the rules of a model's client look for in it, and something every client has.</summary>
    private const string LogsChat = "GetService<LoggingChatClient>() is null";

    private const string NamesChat = "GetService<ChatClientMetadata>() is null";

    private const string LogsEmbeddings = "GetService<LoggingEmbeddingGenerator<string, Embedding<float>>>() is null";

    private const string NamesEmbeddings = "GetService<EmbeddingGeneratorMetadata>() is null";

    /// <summary>What is said of a rule that finds nothing in its example, planted or configured.</summary>
    private static readonly string[] Unreported =
    [
        "does not report its probe: no violation names the planted example",
        "does not report its probe: it finds nothing with the services the probe configures",
    ];

    private static readonly string Packs = Path.Combine(Repository.Root, "packs");

    /// <summary>Every rule of the packs has a probe; there is no list to add one without to, and no way for it to say so.</summary>
    [Fact]
    public void Every_rule_of_the_packs_has_a_probe()
    {
        var rules = PacksRules();

        rules
            .Where(rule => !rule.Source.Contains("public RuleProbe Probe =>", StringComparison.Ordinal))
            .Select(rule => rule.Name)
            .ShouldBeEmpty();
        rules
            .Where(rule => rule.Source.Contains("RuleProbe.Undeclared", StringComparison.Ordinal))
            .Select(rule => rule.Name)
            .ShouldBeEmpty();
    }

    /// <summary>A rule without a probe is undeclared; nothing else a project's own rule could say would mean the same.</summary>
    [Fact]
    public void A_rule_can_say_only_that_its_probe_is_undeclared()
    {
        var template = File.ReadAllText(Path.Combine(Packs, "base", "core", "templates", "tests", "RuleProbe.cs.sbn"));

        ReadyMadeProbe().Matches(template).Select(probe => probe.Groups[1].Value).ShouldBe(["Undeclared"]);
    }

    /// <summary>The project's own files say nothing of a rule it does not have (ADR-0001).</summary>
    [Fact]
    public void A_project_names_no_rule_that_it_does_not_have()
    {
        using var project = new GeneratedProject("lean-crud");
        var sources = Directory
            .EnumerateFiles(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests"), "*.cs", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText);
        var absent = PacksRules().Select(rule => rule.Name).Distinct().Where(rule => !sources.ContainsKey(rule)).ToList();

        absent.ShouldNotBeEmpty();
        absent
            .Where(rule => sources.Values.Any(source => source.Contains($"\"{rule}\"", StringComparison.Ordinal)))
            .ShouldBeEmpty();
    }

    /// <summary>
    /// Each kind of input a probe plants (compiled types, two modules, sources, a workflow, a host's endpoints, one
    /// module) with a rule whose filter is broken there. All of them pass on the project; the probe finds each.
    /// </summary>
    [Fact]
    public void A_rule_whose_filter_matches_nothing_is_named_by_its_probe()
    {
        using var project = new GeneratedProject("lean-crud", "backend.authorization=claims", "backend.test.assertions=awesome-assertions");
        project.AddModule("billing");
        Record(project, "0.15.0");
        Break(project, "NoControllers", "\"Microsoft.AspNetCore.Mvc.ControllerBase\"", "\"Microsoft.AspNetCore.Mvc.ControllerRoot\"");
        Break(project, "EveryPolicyIsRegisteredByOneModule", "\".Api\"", "\".Web\"");
        Break(project, "OnlyModulePoliciesCheckClaims", "\"HasClaim\" when", "\"HasClaims\" when");
        Break(project, "WorkflowsDeclareTheirPermissions", "\".yml\"", "\".yml.txt\"");
        Break(project, "EveryEndpointDeclaresItsAuthorization", "GetOrderedMetadata<IAuthorizeData>().Count == 0", "GetOrderedMetadata<IAuthorizeData>().Count < 0");
        Break(project, "ModuleHasOneModel", "\"ReadModel\"", "\"ReadSide\"");
        Break(project, "NoAssertionIsReachedThroughANullConditional", "conditional.WhenNotNull == node", "conditional.Expression == node");
        project.Build("tests/Architecture.Tests");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldBe(0, output);
        Findings(output).Select(finding => finding.Split(' ')[0]).ShouldBe(
            [
                "BillingHasOneModel",
                "EveryEndpointDeclaresItsAuthorization",
                "EveryPolicyIsRegisteredByOneModule",
                "NoAssertionIsReachedThroughANullConditional",
                "NoControllers",
                "OnlyModulePoliciesCheckClaims",
                "WorkflowsDeclareTheirPermissions",
            ],
            ignoreOrder: true,
            customMessage: output);
        Findings(output).ShouldAllBe(finding => finding.Contains("does not report its probe: no violation names the planted example", StringComparison.Ordinal), output);
    }

    /// <summary>
    /// The base's rules, its style rules, the guard ban and the assertion rule, each broken so that it still passes on the
    /// project: each one's probe finds it, and the rules together are named, no other.
    /// </summary>
    [Fact]
    public void Each_base_and_style_rule_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("ArgumentsHoldNoLongOrNestedCreation", "OfType<BaseArgumentListSyntax>()", "OfType<BracketedArgumentListSyntax>()"),
            ("ArgumentsOfALongCallAreOnePerLine", "list.Arguments.Count < 2 ||", "list.Arguments.Count < 9 ||"),
            ("BackendFailsWithoutAScope", "return Violations(workflow);", "return Violations(workflow).Take(0);"),
            ("ConditionsAreShortOrNamed", "MaximumOperators = 1", "MaximumOperators = 9"),
            ("ConstructorsThatOnlyAssignArePrimary", "SyntaxKind.PublicKeyword)) return false", "SyntaxKind.FileKeyword)) return false"),
            ("DeclaredParametersAreOnePerLine", "or DelegateDeclarationSyntax\n", "\n"),
            ("EndpointsAndConsumersMakeNoValueObjects", "\"Consumer\"", "\"Listener\""),
            ("EveryEndpointPolicyIsRegisteredByItsModule", "ApiSuffix = \".Api\"", "ApiSuffix = \".Web\""),
            ("EveryModuleHasOneIModule", "\".Api\"", "\".Web\""),
            ("ExtensionMembersAreDeclaredInExtensionBlocks", "SyntaxKind.ThisKeyword", "SyntaxKind.FileKeyword"),
            ("GlobalJsonSelectsTheTestingPlatform", "runner.GetString() != Runner", "runner.GetString() == \"VSTest\""),
            ("GuardBanReachesEveryProject", "if (reads)", "if (reads || output.Length > 0)"),
            ("GuardClausesStandOnOneLine", "folded.Length <= MaximumLineLength", "folded.Length < 0"),
            ("IntegrationTestsDeclareTheirModules", "[\"Fact\"", "[\"Facts\""),
            ("LogPlaceholdersNameNoPersonalData", "is \"LoggerMessage\"", "is \"LogMessage\""),
            ("NoAssertionIsReachedThroughANullConditional", "conditional.WhenNotNull == node", "conditional.Expression == node"),
            ("NoSecretInSettings", "[\"secret\", ", "[\"secrets\", "),
            ("OnlyGuardsGoWithoutBraces", "statement when !IsGuard(statement)", "statement when statement.Else is not null"),
            ("OnlyTheTokenNamesTheCaller", "\"BindAsync\"", "\"TryBindAsync\""),
            ("OptionsAndSettingsAreFilledByInitializers", "[\"Options\", ", "[\"Choices\", "),
            ("ProviderSdksStayOutOfDomainAndApplication", "\".Application\"", "\".UseCases\""),
            ("ServicesComeThroughTheConstructor", "[\"IServiceProvider\", ", "[\"IProvider\", "),
            ("StandardResilienceHandlerOnlyInServiceDefaults", "Registration = \"AddStandardResilienceHandler\"", "Registration = \"AddStandardResilience\""),
            ("TheAppHostRunsWhatItBuilt", "[\"AddProject\", ", "[\"AddProjects\", "),
            ("TheProjectNamesOneNodeVersion", "\"actions/setup-node@\"", "\"actions/setup-nodejs@\""),
            ("WorkflowActionsArePinned", "{ Value: \"uses\" }", "{ Value: \"use\" }"),
        ];
        using var project = new GeneratedProject("saas-ai-react", "backend.authorization=roles");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of a project of services: its service hosts, its modules' errors and answers, and roles.</summary>
    [Fact]
    public void Each_rule_of_services_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("DomainErrorsCarryNoHttp", "Kernel.ApiError\"", "Kernel.HttpError\""),
            ("ErrorsAreSealedRecords", "!error.IsSealed", "error.IsInterface"),
            ("EveryServiceHostKnowsItsModule", ".Any(metadata => metadata.Key == \"ModuleName\" &&", ".All(metadata => metadata.Key != \"ModuleName\" ||"),
            ("EveryServiceHostRunsExactlyOneModule", "modules != 1", "modules < 1"),
            ("HandlersReturnResults", "\"Handler\"", "\"UseCase\""),
            ("ModulesDoNotReferenceEachOther", ".Modules.\";", ".Contexts.\";"),
            ("NoNullableReturns", "\".Domain\"", "\".Core\""),
            ("NoTenantIds", "[\"TenantId\", ", "[\"TenantKey\", "),
            ("OnlyModulePoliciesCheckRoles", "== \"IsInRole\" =>", "== \"InRole\" =>"),
            ("ServicesDoNotReferenceEachOther", "ServiceHostReferences.ModuleOf(reference) != service.Key", "reference == service.Key"),
            ("SingletonsLiveOnTheEdge", "[\"/me\", ", "[\"/myself\", "),
        ];
        using var project = new GeneratedProject("saas-services-vue", "backend.authorization=roles");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of a project with a tenant column, Entra ID, nullable absence and minimal results.</summary>
    [Fact]
    public void Each_rule_of_tenancy_and_absence_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("AbsenceIsANullableReference", "Identifier.ValueText: \"Option\"", "Identifier.ValueText: \"Maybe\""),
            ("AcrossTenantsRequiresTheCrossTenantRole", "GetMetadata<ReadsAcrossTenants>() is not null)", "OfType<Type>().Contains(typeof(ReadsAcrossTenants)))"),
            ("ErrorsDeriveFromApiError", "\"Error\"", "\"Mistake\""),
            ("ForTenantRequiresTheCrossTenantRole", "GetMetadata<WritesForTenant>() is not null)", "OfType<Type>().Contains(typeof(WritesForTenant)))"),
            ("ModulesDoNotReferenceEachOther", ".Modules.\";", ".Contexts.\";"),
            ("NoNullForgivingOperatorInSrc", "SyntaxKind.SuppressNullableWarningExpression", "SyntaxKind.None"),
            ("NoSentinelStandsForAbsence", "SyntaxKind.CoalesceExpression) => coalesce.Right", "SyntaxKind.None) => coalesce.Right"),
            ("OnlyTheAppHostRunsTheStandIn", "token.Text.Contains(", "token.Text.Equals("),
            ("TenantScopeBeginsOnlyOutsideRequests", "ValueText: \"Begin\"", "ValueText: \"Start\""),
            ("WritesSharedRecordsRequiresTheCrossTenantRole", "GetMetadata<SharedRecordsWriter>() is not null)", "OfType<Type>().Contains(typeof(SharedRecordsWriter)))"),
        ];
        using var project = new GeneratedProject(
            "saas-standard-react",
            "backend.auth=entra-id",
            "backend.authorization=roles",
            "backend.absence=nullable",
            "backend.result-style=minimal");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules that differ with any OpenID Connect provider, a schema per tenant and results that are a union.</summary>
    [Fact]
    public void Each_rule_of_schemas_and_unions_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("DomainErrorsCarryNoHttp", "Kernel.ApiError\"", "Kernel.HttpError\""),
            ("ErrorsAreSealedRecords", "!error.IsSealed", "error.IsInterface"),
            ("HandlersReturnResults", "\"Handler\"", "\"UseCase\""),
            ("NoTenantIds", "[\"TenantId\", ", "[\"TenantKey\", "),
            ("ProviderNeutralHost", "token.Text.Contains(", "token.Text.Equals("),
        ];
        using var project = new GeneratedProject(
            "saas-standard-react",
            "backend.auth=generic-oidc",
            "backend.tenancy=schema-per-tenant",
            "backend.result-style=union");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of a project without authentication and of its CRUD modules.</summary>
    [Fact]
    public void Each_rule_of_crud_without_authentication_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("BillingEntitiesKnowNoPersistence", "\"Microsoft.EntityFrameworkCore\"", "\"Microsoft.EntityFrameworkCores\""),
            ("NoAuthentication", "GetOrderedMetadata<IAuthorizeData>().Count > 0", "GetOrderedMetadata<IAuthorizeData>().Count > 9"),
        ];
        using var project = new GeneratedProject("lean-crud", "backend.auth=none");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>
    /// The rules of domain-driven modules, their data and their communication. A module's rule is named after the module:
    /// <c>BillingDomainIsPure</c> is <c>ModuleDomainIsPure</c> for billing.
    /// </summary>
    [Fact]
    public void Each_rule_of_domain_driven_modules_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("AggregatesHaveNoPublicSetters", "BuildingBlocks.Domain.AggregateRoot`1", "BuildingBlocks.Domain.AggregateRoot`2"),
            ("BillingDomainIsPure", "name.StartsWith(\"System.\", StringComparison.Ordinal)", "name.StartsWith(\"\", StringComparison.Ordinal)"),
            ("BillingHandlersBuildNoDtos", "EndsWith(\"Dto\"", "EndsWith(\"Dtos\""),
            ("BillingOnlyMappingsBuildDtos", "EndsWith(\"Dto\"", "EndsWith(\"Dtos\""),
            ("EveryDomainEventHasAReaction", "EndsWith(\".Domain\"", "EndsWith(\".Domains\""),
            ("EveryModuleServiceIsRegisteredOnce", "ApplicationSuffix = \".Application\"", "ApplicationSuffix = \".Applications\""),
            ("IntegrationEventsAreVersionedRecords", ".Contracts.IIntegrationEvent\"", ".Contracts.IIntegrationEvents\""),
            ("ModuleApisBelongToTheirModule", ".Where(ModuleApis.IsModuleApi)", ".Where(type => ModuleApis.IsModuleApi(type) && type.IsClass)"),
            ("NoDapper", "Dapper = \"Dapper\"", "Dapper = \"Dappers\""),
            ("OneDbContextPerModule", "\"Microsoft.EntityFrameworkCore.DbContext\"", "\"Microsoft.EntityFrameworkCore.DbContexts\""),
            ("RequestsLiveInCommandsOrQueries", "\"ICommand`1\"", "\"ICommand`2\""),
            ("SqlCommandsAreNotLoggedAtInformation", "if (LogsSql(logging, provider))", "if (provider is not null && LogsSql(logging, provider))"),
        ];
        using var project = new GeneratedProject(
            "saas-standard-react",
            "module.communication=integration-events,contract-interface");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of strict event-sourced modules, whose events are in Marten and whose reads are projections.</summary>
    [Fact]
    public void Each_rule_of_strict_event_sourced_modules_whose_filter_is_broken_is_named_by_its_probe()
    {
        const string AllAssemblies = "[.. model.AssembliesOf(module)]";
        const string NoAssemblies = "[.. model.AssembliesOf(module).Take(0)]";
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("BillingAggregatesHaveNoPublicSetters", "SetMethod is { IsPublic: true }", "SetMethod is { IsPublic: true, IsAbstract: true }"),
            ("BillingEventSourcedDomainIsPure", "name.StartsWith(\"System.\", StringComparison.Ordinal)", "name.StartsWith(\"\", StringComparison.Ordinal)"),
            ("BillingEventsTakeValueObjectsByConstructor", "EventSourcing.IDomainEvent\"", "EventSourcing.IDomainEvents\""),
            ("BillingHoldsNoPrimitives", AllAssemblies, NoAssemblies),
            ("BillingModelsHoldNoPrimitives", AllAssemblies, NoAssemblies),
            ("BillingQueriesHoldNoPrimitives", AllAssemblies, NoAssemblies),
            ("BillingTypeParametersExcludeNull", "type.IsGenericTypeDefinition", "type.IsEnum && type.IsGenericTypeDefinition"),
            ("BillingValueObjectsHaveOneValue", "!= 1)", "> 9)"),
            ("EventsAreAppliedByAnAggregate", "EventSourcing.IDomainEvent\"", "EventSourcing.IDomainEvents\""),
            ("IdentitiesAreNamedIdentifier", "OldSuffix = \"Id\"", "OldSuffix = \"Ids\""),
            ("MartenWritesAreCommitted", "[\"SaveAsync\", \"PublishAsync\"]", "[\"SavesAsync\", \"PublishesAsync\"]"),
            ("OnlyInfrastructureUsesMarten", "reference.Name is \"Marten\"", "reference.Name is \"Martens\""),
            ("QueriesReadOnlyReadModels", "Contains(\".Queries\"", "Contains(\".Querys\""),
        ];
        using var project = new GeneratedProject(
            "lean-crud",
            "module.style=event-sourced",
            "module.ddd-depth=strict",
            "module.cqrs=physical");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of reads through Dapper and of a module whose events are in KurrentDB.</summary>
    [Fact]
    public void Each_rule_of_dapper_and_kurrentdb_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("DapperReadsOnlyInQueryHandlers", "ICommandHandler`2", "ICommandHandler`3"),
            ("OnlyInfrastructureUsesKurrentDb", "reference.Name is \"KurrentDB\"", "reference.Name is \"KurrentDBs\""),
        ];
        using var project = new GeneratedProject(
            "lean-crud",
            "backend.data-access.reads=dapper",
            "module.style=event-sourced",
            "module.cqrs=logical",
            "module.event-store=kurrentdb");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>
    /// The base's rules that run something of the project instead of reading it, the rule about the rules' scopes, and
    /// those of a project without a broker, a model, files or e-mail.
    /// </summary>
    [Fact]
    public void Each_rule_of_behaviour_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("ConsumersHandleIntegrationEvents", "\"Consumer\"", "\"Listener\""),
            ("EveryIntegrationTestClassRunsInOneShard", "found.Times != 1", "found.Times > 1"),
            ("EveryRequestHasOneHandler", ".IQuery`1\"", ".IQuery`2\""),
            ("EveryRuleLooksAtSomething", "scope.Problem is not null", "scope.Problem is \"\""),
            ("HttpClientsRetryOnlyIdempotentMethods", "attempts != expected", "attempts == 0"),
            ("LostConcurrentWritesAnswer409", "if (answer is not null)", "if (answer is \"\")"),
            ("NoBlobStorage", "AzureStorage = \"Azure.Storage\"", "AzureStorage = \"Azure.Storages\""),
            ("NoEmail", "[\"MailKit\", ", "[\"MailKits\", "),
            ("NoModelClients", " \"OpenAI\",", " \"OpenAIs\","),
            ("PersonalDataIsErasedFromLogs", "Text.Contains(Address,", "Text.Contains(Address + Address,"),
            ("RetryEveryMethodOptsAClientBackIn", "attempts != expected", "attempts == 0"),
            ("UseCasesAreLoggedOnce", "return violations;", "return [.. violations.Take(0)];"),
        ];
        using var project = new GeneratedProject("lean-crud");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of a project with a broker, OpenAI, agents, dashboards, MCP, gRPC, files and e-mail.</summary>
    [Fact]
    public void Each_rule_of_agents_and_services_outside_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("AgentToolsGoThroughTheDispatcher", "typeof(AITool).IsAssignableFrom(called.ReturnType)", "typeof(AITool).IsSubclassOf(called.ReturnType)"),
            ("AgentUiGoesThroughAQuery", "Sdk = \"AGUI\"", "Sdk = \"AGUIs\""),
            ("AgentsLiveInApplication", "AgentFramework = \"Microsoft.Agents.AI\"", "AgentFramework = \"Microsoft.Agents.AIs\""),
            ("BlobStorageSdkStaysInBuildingBlocks", "AzureStorage = \"Azure.Storage\"", "AzureStorage = \"Azure.Storages\""),
            ("ConsumersAreLoggedOnce", "!LogsConsumers(call.ArgumentList, []) &&", "call.ArgumentList.Arguments.Count > 9 &&"),
            ("ConsumersHandleIntegrationEvents", "\"Consumer\"", "\"Listener\""),
            ("EveryAgentToolRequestHasAnEndpoint", "request => !sent.Contains(", "request => request.IsEnum && !sent.Contains("),
            ("EveryAgentToolRequestIsValid", ".SelectMany(DispatcherTool.Problems)", ".Where(request => request.IsEnum).SelectMany(DispatcherTool.Problems)"),
            ("EveryMcpToolIsValid", "problems.AddRange(scan.Problems)", "problems.AddRange(scan.Problems.Take(0))"),
            ("EveryWidgetIsADeclaredModuleQuery", "problems.AddRange(WidgetCatalog.Misplaced(assembly))", "problems.AddRange(WidgetCatalog.Misplaced(assembly).Take(0))"),
            ("GrpcServicesOnlyDispatch", "\"Grpc.Core.BindServiceMethodAttribute\"", "\"Grpc.Core.BindServiceMethodsAttribute\""),
            ("McpClientsAreCreatedOnlyByTheBuildingBlocks", "Sdk = \"ModelContextProtocol\"", "Sdk = \"ModelContextProtocols\""),
            ("ModulesSearchOnlyTheirOwnVectors", "if (context.IsGenericParameter)", "if (context.IsEnum)"),
            ("ModulesUseOnlyTheirOwnContainer", "if (owner.IsGenericParameter)", "if (owner.IsEnum)"),
            ("NoDomainEventReactionSendsEmail", "typeof(IEmailSender).IsAssignableFrom", "typeof(IEmailSender).IsSubclassOf"),
            ("NoSmtpPasswordInSettings", "name.Equals(\"SmtpPassword\"", "name.Equals(\"SmtpPasswords\""),
            ("OnlyTheEmailWiringNamesMailKit", "[\"MailKit\", ", "[\"MailKits\", "),
            ("OpenAIGeneratesTheProjectsEmbeddings", LogsEmbeddings, NamesEmbeddings),
            ("OpenAIIsTheProjectsModel", LogsChat, NamesChat),
            ("TheDashboardAgentSavesNothing", "== typeof(ICommand<>)", "== typeof(ICommandHandler<,>)"),
        ];
        using var project = new GeneratedProject(
            "saas-ai-react",
            "backend.api-protocols=rest,grpc",
            "backend.mcp=server,client",
            "backend.blob-storage=azure-blob",
            "backend.email=smtp");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The same rules where they differ with services, and those of Azure OpenAI.</summary>
    [Fact]
    public void Each_rule_of_agents_in_services_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("AgentUiGoesThroughAQuery", "Sdk = \"AGUI\"", "Sdk = \"AGUIs\""),
            ("AzureOpenAIGeneratesTheProjectsEmbeddings", LogsEmbeddings, NamesEmbeddings),
            ("AzureOpenAIIsTheProjectsModel", LogsChat, NamesChat),
            ("EveryAgentToolRequestHasAnEndpoint", "request => !sent.Contains(", "request => request.IsEnum && !sent.Contains("),
            ("EveryMcpToolIsValid", "problems.AddRange(scan.Problems)", "problems.AddRange(scan.Problems.Take(0))"),
            ("LostConcurrentWritesAnswer409", "if (answer is not null)", "if (answer is \"\")"),
            ("ModulesSearchOnlyTheirOwnVectors", "if (context.IsGenericParameter)", "if (context.IsEnum)"),
        ];
        using var project = new GeneratedProject(
            "saas-services-vue",
            "backend.authorization=roles",
            "backend.llm=azure-openai",
            "backend.llm.agents=agent-framework",
            "backend.llm.extras=rag",
            "backend.mcp=server",
            "frontend.agent-ui=ag-ui");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of Ollama without agents, and of Wolverine as the mediator.</summary>
    [Fact]
    public void Each_rule_of_ollama_and_the_wolverine_mediator_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("EveryRequestHasOneHandler", ".IQuery`1\"", ".IQuery`2\""),
            ("NoAgentFramework", "AgentFramework = \"Microsoft.Agents.AI\"", "AgentFramework = \"Microsoft.Agents.AIs\""),
            ("OllamaGeneratesTheProjectsEmbeddings", LogsEmbeddings, NamesEmbeddings),
            ("OllamaIsTheProjectsModel", LogsChat, NamesChat),
            ("UseCasesAreLoggedOnce", "return violations;", "return [.. violations.Take(0)];"),
        ];
        using var project = new GeneratedProject(
            "saas-standard-react",
            "backend.mediator=wolverine",
            "backend.llm=ollama",
            "backend.llm.extras=rag");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rules of Anthropic's model and of agents without a panel.</summary>
    [Fact]
    public void Each_rule_of_anthropic_without_an_agent_panel_whose_filter_is_broken_is_named_by_its_probe()
    {
        (string Rule, string Filter, string Broken)[] breaks =
        [
            ("AnthropicIsTheProjectsModel", LogsChat, NamesChat),
            ("NoAgentUi", "Sdk = \"AGUI\"", "Sdk = \"AGUIs\""),
        ];
        using var project = new GeneratedProject(
            "lean-crud",
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework");

        NamesEachBrokenRule(project, breaks);
    }

    /// <summary>The rule that runs the probes reports itself when it no longer reports any other rule.</summary>
    [Fact]
    public void The_rule_that_runs_the_probes_is_named_by_its_own_when_it_names_no_other()
    {
        using var project = new GeneratedProject("lean-crud");

        NamesEachBrokenRule(project, [("EveryRuleFailsOnItsProbe", "probe.Problem is not null", "probe.Problem is \"\"")]);
    }

    /// <summary>
    /// A rule that runs the project's services hands them to its model last, which adds the probe's: nothing on the
    /// project. One that never does is named, and so is one the project breaks with nothing planted.
    /// </summary>
    [Fact]
    public void A_rule_of_the_projects_services_is_proven_on_services_its_probe_configures()
    {
        using var project = new GeneratedProject("lean-crud");
        project.WriteTypes(Rules, """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleOfServices : IArchitectureRule
            {
                public string Description => "No service is a text.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("it searches services of its own");

                public RuleProbe Probe => RuleProbe.Configuring(services => services.AddSingleton("a text"));

                public IEnumerable<string> Violations(ArchitectureModel model)
                {
                    var services = new ServiceCollection();
                    model.Configure(services);
                    return services.Select(service => $"{service.ServiceType.Name} is a service.");
                }
            }

            public sealed class OwnRuleThatNeverConfigures : IArchitectureRule
            {
                public string Description => "No service is a text.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("it searches services of its own");

                public RuleProbe Probe => RuleProbe.Configuring(services => services.AddSingleton("a text"));

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    new ServiceCollection().Select(service => $"{service.ServiceType.Name} is a service.");
            }

            public sealed class OwnRuleTheProjectBreaks : IArchitectureRule
            {
                public string Description => "The project has no root.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("it searches services of its own");

                public RuleProbe Probe => RuleProbe.Configuring(services => services.AddSingleton("a text"));

                public IEnumerable<string> Violations(ArchitectureModel model) => ["The project has a root."];
            }

            public sealed class OwnRuleThatPlantsBesideServices : IArchitectureRule
            {
                public string Description => "No service is a text.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("it searches services of its own");

                public RuleProbe Probe => RuleProbe
                    .Configuring(services => services.AddSingleton("a text"))
                    .With("src/Planted.cs", "public class Planted;");

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }
            """);
        project.Build("tests/Architecture.Tests");
        Record(project, "0.15.0");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("The project has a root.", customMessage: output);
        Findings(output).ShouldBe(
            [
                "OwnRuleThatNeverConfigures does not report its probe: it finds nothing with the services the probe configures. A rule calls model.Configure(services) last, on the services it builds.",
                "OwnRuleThatPlantsBesideServices has a probe that configures services and plants files: Configuring runs the rule on the project itself, where no file is planted.",
                "OwnRuleTheProjectBreaks cannot be proven: the project itself breaks the rule, with nothing configured by its probe. Fix that first. It reported: The project has a root.",
            ],
            customMessage: output);
    }

    /// <summary>
    /// Before the first module a project of services has no host to run an example in: a rule that asks the model for the
    /// hosts is not named, and one that runs services of its own and never configures them still is.
    /// </summary>
    [Fact]
    public void A_rule_of_service_hosts_waits_for_the_first_service_and_no_other_does()
    {
        using var project = new GeneratedProject("saas-services-vue");
        project.WriteTypes(Rules, """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleThatNeverConfigures : IArchitectureRule
            {
                public string Description => "No service is a text.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("it searches services of its own");

                public RuleProbe Probe => RuleProbe.Configuring(services => services.AddSingleton("a text"));

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    new ServiceCollection().Select(service => $"{service.ServiceType.Name} is a service.");
            }
            """);
        project.Build("tests/Architecture.Tests");
        Record(project, "0.15.0");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldBe(0, output);
        Findings(output).Select(finding => finding.Split(' ')[0]).ShouldBe(["OwnRuleThatNeverConfigures"], customMessage: output);
    }

    /// <summary>The rules still pass on the project with their filters broken; their probes, and no other rule's, are named.</summary>
    private static void NamesEachBrokenRule(
        GeneratedProject project,
        (string Rule, string Filter, string Broken)[] breaks)
    {
        project.AddModule("billing");
        Record(project, "0.15.0");
        foreach (var (rule, filter, broken) in breaks)
        {
            Break(project, FileOf(rule), filter, broken);
        }

        project.Build("tests/Architecture.Tests");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldBe(0, output);
        Findings(output).Select(finding => finding.Split(' ')[0]).ShouldBe(breaks.Select(rule => rule.Rule), ignoreOrder: true, customMessage: output);
        Findings(output).ShouldAllBe(finding => Unreported.Any(reason => finding.Contains(reason, StringComparison.Ordinal)), output);
    }

    /// <summary>
    /// A project's own rule written before rules had a probe compiles, with the helpers it calls, is reported, and fails
    /// from the release after; a probe that proves nothing is a finding too. No rule of fabric's is named, whether or not
    /// it has its probe yet.
    /// </summary>
    [Fact]
    public void A_projects_own_rule_without_a_probe_is_reported_and_fails_from_the_release_after()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.WriteTypes(Rules, """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleFromBefore : IArchitectureRule
            {
                public string Description => "Was written before rules had a probe, and reads the workflows as rules did then.";

                public RuleScope Scope(ArchitectureModel model) =>
                    RuleScope.Of("the workflows", Workflows.Names())
                        .And(RuleScope.Of("the sources under src and tests", Sources.All));

                public IEnumerable<string> Violations(ArchitectureModel model)
                {
                    var (_, problem) = Workflows.Load("ci.yml");
                    return problem is null ? [] : [problem];
                }
            }

            public sealed class OwnRuleWithAProbe : IArchitectureRule
            {
                public string Description => "No source is named after a planet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.Of("the sources under src and tests", model.Sources);

                public RuleProbe Probe => RuleProbe.Planting("src/PlantedMars.cs", "public class PlantedMars;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.Sources
                        .Where(tree => tree.FilePath.EndsWith("Mars.cs", StringComparison.Ordinal))
                        .Select(tree => $"{tree.FilePath} is a planet.");
            }

            public sealed class OwnRuleThatNamesSomethingElse : IArchitectureRule
            {
                public string Description => "Finds something, but not what is wrong.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.Of("the sources under src and tests", model.Sources);

                public RuleProbe Probe => RuleProbe.Planting("src/PlantedMars.cs", "public class PlantedMars;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.Sources
                        .Where(tree => tree.FilePath.EndsWith("Mars.cs", StringComparison.Ordinal))
                        .Select(_ => "Something is wrong.");
            }

            public sealed class OwnRuleWhoseExampleDoesNotCompile : IArchitectureRule
            {
                public string Description => "No module holds a type of another planet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.OfModules(model);

                public RuleProbe Probe => RuleProbe.Planting(
                    "src/Modules/Planted/Planted.Domain/PlantedMars.cs",
                    "public class PlantedMars : Planet;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.ModuleAssemblies
                        .SelectMany(assembly => assembly.GetTypes())
                        .Where(type => type.Name.EndsWith("Mars", StringComparison.Ordinal))
                        .Select(type => type.Name);
            }
            """);
        project.Build("tests/Architecture.Tests");
        Record(project, "0.15.0");

        var (reported, report) = project.Test(Tests);

        reported.ShouldBe(0, report);
        Findings(report).ShouldBe(
            [
                "OwnRuleFromBefore declares no probe: implement Probe with RuleProbe.Planting, a file that breaks the rule and whose path or content is named planted, so that its violation names it.",
                "OwnRuleThatNamesSomethingElse does not report its probe: no violation names the planted example. It reported: Something is wrong.",
                "OwnRuleWhoseExampleDoesNotCompile has a probe that could not run: the example planted under src/Modules/Planted/Planted.Domain does not compile: src/Modules/Planted/Planted.Domain/PlantedMars.cs(1,28): error CS0246: The type or namespace name 'Planet' could not be found (are you missing a using directive or an assembly reference?)",
            ],
            customMessage: report);

        Record(project, "0.16.0");
        var (enforced, failure) = project.Test(Tests);

        enforced.ShouldNotBe(0, failure);
        failure.ShouldContain("OwnRuleFromBefore declares no probe", customMessage: failure);
    }

    /// <summary>Every architecture rule's template: its name and its text.</summary>
    private static List<(string Name, string Source)> PacksRules() =>
    [
        .. Directory
            .EnumerateFiles(Packs, "*.cs.sbn", SearchOption.AllDirectories)
            .Select(path => (Name: Path.GetFileName(path)[..^".cs.sbn".Length], Source: File.ReadAllText(path)))
            .Where(rule => RuleClass().IsMatch(rule.Source)),
    ];

    /// <summary>The project as the given fabric wrote it, so what is report-only does not depend on this build's version.</summary>
    private static void Record(GeneratedProject project, string generator)
    {
        var fabricYaml = File.ReadAllText(Path.Combine(project.ProjectDirectory, "fabric.yaml"));
        project.Write("fabric.yaml", Generator().Replace(fabricYaml, $"generator: {generator}"));
    }

    private static void Break(
        GeneratedProject project,
        string rule,
        string filter,
        string broken)
    {
        var file = $"{Rules}/{rule}.cs";
        var source = File.ReadAllText(Path.Combine(project.ProjectDirectory, file));
        source.ShouldContain(filter, Case.Sensitive, rule);
        project.Write(file, source.Replace(filter, broken, StringComparison.Ordinal));
    }

    /// <summary>The file a rule is written in: that of a module's rule is <c>Module&lt;Rule&gt;</c>, written once for every module.</summary>
    private static string FileOf(string rule) =>
        rule.StartsWith("Billing", StringComparison.Ordinal) ? $"Module{rule["Billing".Length..]}" : rule;

    private static List<string> Findings(string output) =>
        [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..])];

    [GeneratedRegex(@"\bclass\b[^{;]*:\s*IArchitectureRule\b")]
    private static partial Regex RuleClass();

    [GeneratedRegex("^generator: .*$", RegexOptions.Multiline)]
    private static partial Regex Generator();

    [GeneratedRegex(@"^    public static RuleProbe (\w+) (?:\{|=)", RegexOptions.Multiline)]
    private static partial Regex ReadyMadeProbe();
}
