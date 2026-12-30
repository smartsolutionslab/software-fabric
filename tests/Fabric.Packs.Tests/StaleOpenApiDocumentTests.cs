using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// A generated integration run says that web/app/openapi.json was rewritten only when the copy's own test fails with its
/// stale message (#1127); any other run fails as itself, with the whole output.
/// The first two outputs are shortened from real runs.
/// </summary>
public sealed class StaleOpenApiDocumentTests
{
    private const string StaleCopy = """
        failed Shop.Integration.Tests.OpenApiDocumentTests.The_frontends_copy_of_the_openapi_document_is_current (43ms)
          Shouldly.ShouldAssertException : actual
              should be
          Additional Info:
              web/app/openapi.json was stale and has been rewritten: commit it and run pnpm codegen in web/app.
        Test run summary: Failed!
        """;

    /// <summary>The application did not start, so every test failed, the copy's too, and nothing was rewritten.</summary>
    private const string NotStarted = """
        info: AppHost.Resources.keycloak[0]
              5: Unable to find image 'quay.io/keycloak/keycloak:26.6' locally
              6: Error response from daemon: failed to resolve reference "quay.io/keycloak/keycloak:26.6"
        failed Shop.Integration.Tests.HostTests.The_host_reports_itself_healthy (0ms)
        failed Shop.Integration.Tests.OpenApiDocumentTests.The_frontends_copy_of_the_openapi_document_is_current (0ms)
        Test run summary: Failed!
        """;

    private const string CopyIsCurrent = """
        failed Shop.Integration.Tests.HostTests.The_host_reports_itself_healthy (12ms)
        Test run summary: Failed!
        """;

    [Fact]
    public void A_run_that_rewrote_the_stale_copy_is_accepted()
    {
        Should.NotThrow(() => StaleOpenApiDocument.ShouldBeRewritten(StaleCopy));
    }

    [Theory]
    [InlineData(NotStarted)]
    [InlineData(CopyIsCurrent)]
    public void A_run_that_did_not_rewrite_the_copy_fails_with_its_whole_output(string output)
    {
        var failure = Should.Throw<ShouldAssertException>(() => StaleOpenApiDocument.ShouldBeRewritten(output));

        failure.Message.ShouldStartWith("the integration tests did not say that they rewrote a stale web/app/openapi.json");
        failure.Message.ShouldContain(output);
    }

    /// <summary>The message is the packs': each API client's generated test gives a stale copy this one.</summary>
    [Theory]
    [InlineData("frontend.api-client=orval")]
    [InlineData("frontend.api-client=openapi-fetch")]
    [InlineData("frontend.api-client=rtk-query-codegen", "frontend.state=redux-toolkit")]
    public void The_generated_test_gives_a_stale_copy_the_message_the_check_requires(params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", overrides);

        generated.Errors.ShouldBeEmpty();
        generated.Files.Single(file => file.Path == "tests/Integration.Tests/OpenApiDocumentTests.cs").Content
            .ShouldContain($"\"{StaleOpenApiDocument.Rewritten}\"");
    }
}
