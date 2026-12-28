namespace Fabric.Packs.Tests;

/// <summary>
/// The packs' architecture rules that have no probe yet (#1075), whose templates say <c>RuleProbe.Pending</c>. A rule that
/// gets its probe leaves the list; never add one.
/// </summary>
internal static class RulesWithoutAProbe
{
    public static readonly string[] Names =
    [
        "AgentToolsGoThroughTheDispatcher",
        "AgentUiGoesThroughAQuery",
        "AgentsLiveInApplication",
        "AnthropicIsTheProjectsModel",
        "AzureOpenAIGeneratesTheProjectsEmbeddings",
        "AzureOpenAIIsTheProjectsModel",
        "BlobStorageSdkStaysInBuildingBlocks",
        "ConsumersAreLoggedOnce",
        "ConsumersHandleIntegrationEvents",
        "EveryAgentToolRequestHasAnEndpoint",
        "EveryAgentToolRequestIsValid",
        "EveryIntegrationTestClassRunsInOneShard",
        "EveryMcpToolIsValid",
        "EveryRequestHasOneHandler",
        "EveryRuleFailsOnItsProbe",
        "EveryRuleLooksAtSomething",
        "EveryWidgetIsADeclaredModuleQuery",
        "GrpcServicesOnlyDispatch",
        "HttpClientsRetryOnlyIdempotentMethods",
        "LostConcurrentWritesAnswer409",
        "McpClientsAreCreatedOnlyByTheBuildingBlocks",
        "ModulesSearchOnlyTheirOwnVectors",
        "ModulesUseOnlyTheirOwnContainer",
        "NoAgentFramework",
        "NoAgentUi",
        "NoBlobStorage",
        "NoEmail",
        "NoModelClients",
        "NoSmtpPasswordInSettings",
        "OllamaGeneratesTheProjectsEmbeddings",
        "OllamaIsTheProjectsModel",
        "OnlyTheEmailWiringNamesMailKit",
        "OpenAIGeneratesTheProjectsEmbeddings",
        "OpenAIIsTheProjectsModel",
        "PersonalDataIsErasedFromLogs",
        "RetryEveryMethodOptsAClientBackIn",
        "TheDashboardAgentSavesNothing",
        "UseCasesAreLoggedOnce",
    ];
}
