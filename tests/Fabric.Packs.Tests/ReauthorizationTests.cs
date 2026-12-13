namespace Fabric.Packs.Tests;

/// <summary>
/// A 401 to a token that still looked valid (owner decision on #954): the API client asks the sign-in client to renew the
/// token, asks the host once more, and leaves a second 401 to the sign-in client, which sends the user to sign in again.
/// The handoff is the slot <c>web.api-unauthorized</c>; without browser sign-in it stays empty and a 401 is an error
/// like any other.
/// </summary>
public sealed class ReauthorizationTests
{
    private const string EntraId = "backend.auth=entra-id";
    private const string Msal = "frontend.auth-client=msal";

    private static readonly string[] Reauthorize =
    [
        "src/auth/reauthorize.test.ts > a renewal the identity provider grants answers true",
        "src/auth/reauthorize.test.ts > a renewal that fails answers false, so the user signs in again",
        "src/auth/reauthorize.test.ts > requests the host refused at once share one renewal, and a later one renews again",
        "src/auth/reauthorize.test.ts > however many requests ask, one redirect sends the user to sign in again",
        "src/auth/reauthorize.test.ts > without a sign-in client nothing is renewed and nobody is sent away",
    ];

    private static readonly string[] Unauthorized =
    [
        "src/api/unauthorized.test.ts > a 401 to a token that looked valid renews it and asks once more",
        "src/api/unauthorized.test.ts > a renewal that fails sends the user to sign in again",
        "src/api/unauthorized.test.ts > a 401 to the renewed token too sends the user to sign in again",
        "src/api/unauthorized.test.ts > requests the host refuses at once share one renewal",
    ];

    public static TheoryData<string, string[], string> SignedIn => new()
    {
        { "lean-crud", [], "the app's renews with the UserManager's refresh token and signs in again by redirect" },
        { "saas-standard-vue", [], "the app's renews with the UserManager's refresh token and signs in again by redirect" },
        { "saas-standard-react", [], "the app's renews with the UserManager's refresh token and signs in again by redirect" },
        {
            "lean-crud",
            ["frontend.api-client=openapi-fetch"],
            "the app's renews with the UserManager's refresh token and signs in again by redirect"
        },
        { "saas-standard-react", [EntraId, Msal], "the app's renews silently for the active account and signs in again by redirect" },
        { "saas-standard-vue", [EntraId, Msal], "the app's renews silently for the active account and signs in again by redirect" },
    };

    [Theory]
    [MemberData(nameof(SignedIn))]
    public void With_browser_sign_in_a_401_renews_the_token_once_and_else_sends_the_user_to_sign_in(
        string profile,
        string[] overrides,
        string binding)
    {
        using var project = new GeneratedProject(profile, overrides);
        var plain = DataTableDetailsTests.BuildAndTest(project);

        foreach (var name in Reauthorize.Append($"src/auth/reauthorize.test.ts > {binding}").Concat(Unauthorized))
        {
            plain.ShouldContain($"✓ {name}");
        }
    }

    [Fact]
    public void Without_browser_sign_in_a_401_is_reported_like_any_other_failure()
    {
        using var project = new GeneratedProject("lean-crud", "backend.auth=none");
        var plain = DataTableDetailsTests.BuildAndTest(project);

        plain.ShouldContain("✓ src/api/unauthorized.test.ts > without a sign-in client a 401 is reported like any other failure, asked once");
        plain.ShouldNotContain("src/auth/reauthorize.test.ts");
    }
}
