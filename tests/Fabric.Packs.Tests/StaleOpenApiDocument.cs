namespace Fabric.Packs.Tests;

/// <summary>
/// Reads the generated integration tests' run after a test added an endpoint (#1127). Only the copy's own test failing
/// with the message it gives a stale copy means web/app/openapi.json was rewritten; the same test also fails when, say,
/// the application did not start, which leaves the copy as it was. Then the run fails here, with its whole output.
/// </summary>
internal static class StaleOpenApiDocument
{
    /// <summary>What the API client packs' OpenApiDocumentTests says once it has rewritten the copy.</summary>
    public const string Rewritten = "web/app/openapi.json was stale and has been rewritten: commit it and run pnpm codegen in web/app.";

    private const string FailedTest =
        "failed Shop.Integration.Tests.OpenApiDocumentTests.The_frontends_copy_of_the_openapi_document_is_current";

    public static void ShouldBeRewritten(string integrationTests)
    {
        string[] verdict = [FailedTest, Rewritten];
        if (!verdict.All(line => integrationTests.Contains(line, StringComparison.Ordinal)))
        {
            throw new ShouldAssertException(
                $"the integration tests did not say that they rewrote a stale web/app/openapi.json:\n{integrationTests}");
        }
    }
}
