namespace Fabric.Packs.Tests;

/// <summary>
/// A 401 to a token that still looked valid (owner decision on #954): the API client asks the sign-in client to renew the
/// token, asks the host once more, and leaves a second 401 to the sign-in client, whose sign-in state starts one sign-in
/// however many requests ask, shows a redirect that fails, and starts none while the user signs out.
/// The handoff is the slot <c>web.api-unauthorized</c>; without browser sign-in it stays empty and a 401 is an error
/// like any other.
/// </summary>
public sealed class ReauthorizationTests
{
    private const string EntraId = "backend.auth=entra-id";
    private const string Msal = "frontend.auth-client=msal";
    private const string OidcBinding =
        "the app's renews with the UserManager's refresh token and asks the sign-in state while it is there";
    private const string MsalBinding =
        "the app's renews silently for the active account and asks the sign-in state while it is there";

    private static readonly string[] Reauthorize =
    [
        "src/auth/reauthorize.test.ts > a renewal the identity provider grants answers true",
        "src/auth/reauthorize.test.ts > a renewal that fails answers false, so the user signs in again",
        "src/auth/reauthorize.test.ts > requests the host refused at once share one renewal, and a later one renews again",
        "src/auth/reauthorize.test.ts > a request no renewal cured asks the sign-in state to sign the user in again",
        "src/auth/reauthorize.test.ts > without a sign-in client nothing is renewed and nobody is sent away",
    ];

    private static readonly string[] Unauthorized =
    [
        "src/api/unauthorized.test.ts > a 401 to a token that looked valid renews it and asks once more",
        "src/api/unauthorized.test.ts > a renewal that fails sends the user to sign in again",
        "src/api/unauthorized.test.ts > a 401 to the renewed token too sends the user to sign in again",
        "src/api/unauthorized.test.ts > requests the host refuses at once share one renewal",
        "src/api/unauthorized.test.ts > a late 401 to a token renewed meanwhile is asked again with the new token, without a renewal",
    ];

    // fetchBaseQuery alone reports a body it cannot parse without the host's status (#1065); the other clients' tests answer
    // every 401 with plain text.
    private static readonly string[] Unparsable =
    [
        "src/api/unauthorized.test.ts > a 401 whose body is a page renews the token and asks once more",
        "src/api/unauthorized.test.ts > a 401 whose body is a page sends the user to sign in again when the renewal fails",
        "src/api/unauthorized.test.ts > a page answered with 200 renews nothing",
        "src/api/unauthorized.test.ts > a page answered with 403 renews nothing",
        "src/api/unauthorized.test.ts > a page answered with 502 renews nothing",
    ];

    private static readonly string[] SignInState =
    [
        "however many requests the renewal could not cure, one sign-in starts",
        "a sign-in the API client asked for whose redirect fails is shown",
        "a 401 while the user signs out starts no sign-in",
    ];

    public static TheoryData<string, string[], string> SignedIn => new()
    {
        { "lean-crud", [], OidcBinding },
        { "saas-standard-vue", [], OidcBinding },
        { "saas-standard-react", [], OidcBinding },
        { "lean-crud", ["frontend.api-client=openapi-fetch"], OidcBinding },
        { "saas-standard-react", [EntraId, Msal], MsalBinding },
        { "saas-standard-vue", [EntraId, Msal], MsalBinding },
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

        if (string.Equals(profile, "saas-standard-react", StringComparison.Ordinal))
        {
            foreach (var name in Unparsable)
            {
                plain.ShouldContain($"✓ {name}");
            }
        }

        var signedInTests = profile.EndsWith("-vue", StringComparison.Ordinal)
            ? "src/auth/SignedIn.test.ts"
            : "src/auth/SignedIn.test.tsx";
        foreach (var name in SignInState)
        {
            plain.ShouldContain($"✓ {signedInTests} > {name}");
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
