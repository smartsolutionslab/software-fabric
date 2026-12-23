using Fabric.Core.Catalog;

namespace Fabric.Core.Tests.Catalog;

public class CatalogLinterTests
{
    private static IReadOnlyList<string> Lint(string dimensionsYaml, string profilesYaml = "{}") =>
        CatalogLinter.Check(CatalogReader.Read(
            new StringReader($"""
                version: 1
                profiles: {profilesYaml}
                dimensions:
                {dimensionsYaml}
                """),
            "test.yaml"));

    [Fact]
    public void The_repository_catalog_is_consistent()
    {
        CatalogLinter.Check(CatalogReader.ReadFile(RepositoryRoot.File("catalog", "catalog.yaml"))).ShouldBeEmpty();
    }

    [Fact]
    public void A_changeable_module_scoped_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: module, changeable: true, default: o, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: is changeable but module-scoped; fabric change sets project choices only (ADR-0016 C2)."]);
    }

    [Theory]
    [InlineData("x.z: { scope: project, active-when: \"x.y == p\", options: { q: { tier: supported } } }", "x.z active-when")]
    [InlineData("x.z: { scope: project, requires: [\"x.y != p\"], options: { q: { tier: supported } } }", "x.z requires")]
    [InlineData("x.z: { scope: project, options: { q: { tier: supported, conflicts: [\"x.y == p\"] } } }", "x.z=q")]
    [InlineData("x.z: { scope: project, default-from: x.y, options: { o: { tier: supported } } }", "x.z default-from")]
    public void A_changeable_dimension_another_dimension_depends_on_is_reported(string dependent, string subject)
    {
        Lint($$"""
              x.y: { scope: project, changeable: true, default: o, options: { o: { tier: supported }, p: { tier: supported } } }
              {{dependent}}
            """).ShouldBe([$"x.y: is changeable, but {subject} names it; changing it could change what else is chosen, so it cannot be changeable (ADR-0016 C2)."]);
    }

    [Fact]
    public void A_module_option_changeable_from_another_of_its_options_is_consistent_even_when_another_dimension_names_it()
    {
        Lint("""
              x.y: { scope: module, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [o] } } }
              x.z: { scope: module, active-when: "x.y == p", default: q, options: { q: { tier: supported } } }
            """).ShouldBeEmpty();
    }

    [Fact]
    public void A_project_option_changeable_from_another_of_its_options_is_consistent()
    {
        Lint("""
              x.y: { scope: project, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [o] } } }
            """).ShouldBeEmpty();
    }

    [Fact]
    public void Changeable_from_on_a_dimension_that_is_changeable_in_every_direction_is_reported()
    {
        Lint("""
              x.y: { scope: project, changeable: true, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [o] } } }
            """).ShouldBe(["x.y=p: changeable-from beside changeable: true, which allows every change of x.y already; keep one of the two (ADR-0016 C2, C5)."]);
    }

    [Fact]
    public void A_project_dimension_with_a_transition_that_another_dimension_depends_on_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [o] } } }
              x.z: { scope: project, active-when: "x.y == p", default: q, options: { q: { tier: supported } } }
            """).ShouldBe(["x.y: is changeable, but x.z active-when names it; changing it could change what else is chosen, so it cannot be changeable (ADR-0016 C2)."]);
    }

    [Fact]
    public void Changeable_from_naming_an_option_the_dimension_does_not_have_is_reported()
    {
        Lint("""
              x.y: { scope: module, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [q] } } }
            """).ShouldBe(["x.y=p: changeable-from names 'q', which is not an option of x.y (ADR-0016 C4)."]);
    }

    [Fact]
    public void Changeable_from_naming_its_own_option_is_reported()
    {
        Lint("""
              x.y: { scope: module, default: o, options: { o: { tier: supported }, p: { tier: supported, changeable-from: [p] } } }
            """).ShouldBe(["x.y=p: changeable-from names p itself; a module changes from one option to another (ADR-0016 C4)."]);
    }

    [Fact]
    public void A_setting_default_outside_its_range_is_reported()
    {
        Lint("""
              x.y: { scope: project, options: { o: { tier: supported, settings: { threshold: { default: 6, minimum: 1, maximum: 5 } } } } }
            """).ShouldBe(["x.y=o: setting 'threshold' defaults to 6, outside its range 1 to 5."]);
    }

    [Fact]
    public void A_setting_minimum_above_its_maximum_is_reported()
    {
        Lint("""
              x.y: { scope: project, options: { o: { tier: supported, settings: { threshold: { default: 3, minimum: 5, maximum: 1 } } } } }
            """).ShouldBe(["x.y=o: setting 'threshold' has minimum 5 above its maximum 1."]);
    }

    [Fact]
    public void A_setting_on_a_module_scoped_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: module, default: o, options: { o: { tier: supported, settings: { threshold: { default: 3, minimum: 1, maximum: 5 } } } } }
            """).ShouldBe(["x.y=o: setting 'threshold' is on a module-scoped dimension; settings are project-wide, so only project-scoped options declare them."]);
    }

    [Theory]
    [InlineData("eval.threshold")]
    [InlineData("Threshold")]
    public void A_setting_id_that_is_not_lower_kebab_case_is_reported(string id)
    {
        Lint($$"""
              x.y: { scope: project, options: { o: { tier: supported, settings: { "{{id}}": { default: 3, minimum: 1, maximum: 5 } } } } }
            """).ShouldBe([$"x.y=o: setting '{id}' must be lower-case letters, digits and hyphens, starting with a letter."]);
    }

    [Fact]
    public void Default_from_naming_an_unknown_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, default-from: a.b, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: default-from names unknown dimension 'a.b'."]);
    }

    [Fact]
    public void Default_from_naming_its_own_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, default-from: x.y, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: default-from names its own dimension."]);
    }

    [Fact]
    public void Default_from_naming_a_multi_valued_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, default-from: x.z, options: { o: { tier: supported } } }
              x.z: { scope: project, multi: true, default: [o], options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: default-from names multi-valued x.z; it can follow only a single-valued dimension."]);
    }

    [Fact]
    public void Default_from_on_a_multi_valued_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, multi: true, default-from: x.z, options: { o: { tier: supported } } }
              x.z: { scope: project, default: o, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: default-from is only for a single-valued dimension."]);
    }

    [Fact]
    public void Default_from_beside_a_default_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: o, default-from: x.z, options: { o: { tier: supported } } }
              x.z: { scope: project, default: o, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: has both default and default-from; use one."]);
    }

    [Fact]
    public void Default_from_a_dimension_sharing_no_option_is_reported()
    {
        Lint("""
              x.y: { scope: project, default-from: x.z, options: { o: { tier: supported } } }
              x.z: { scope: project, default: p, options: { p: { tier: supported } } }
            """).ShouldBe(["x.y: default-from names x.z, which shares no option with it, so it never gives a default."]);
    }

    [Fact]
    public void Default_from_a_dimension_sharing_an_option_is_consistent()
    {
        Lint("""
              x.y: { scope: project, default-from: x.z, options: { o: { tier: supported } } }
              x.z: { scope: project, default: o, options: { o: { tier: supported }, p: { tier: supported } } }
            """).ShouldBeEmpty();
    }

    [Fact]
    public void A_condition_naming_an_unknown_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: o, options: { o: { tier: supported, requires: ["a.b == c"] } } }
            """).ShouldBe(["x.y=o: condition 'a.b == c' names unknown dimension 'a.b'."]);
    }

    [Fact]
    public void A_condition_naming_an_unknown_option_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: o, options: { o: { tier: supported, conflicts: ["x.z in (p, q)"] } } }
              x.z: { scope: project, default: p, options: { p: { tier: supported } } }
            """).ShouldBe(["x.y=o: condition 'x.z in (p, q)' names 'q', which is not an option of x.z."]);
    }

    [Fact]
    public void Has_on_a_single_valued_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: o, options: { o: { tier: supported, requires: ["x.z has p"] } } }
              x.z: { scope: project, default: p, options: { p: { tier: supported } } }
            """).ShouldBe(["x.y=o: condition 'x.z has p' uses 'has' on single-valued x.z; use ==, != or in."]);
    }

    [Theory]
    [InlineData("x.z == p", "==")]
    [InlineData("x.z != p", "!=")]
    [InlineData("x.z in (p)", "in")]
    public void A_single_value_operator_on_a_multi_valued_dimension_is_reported(string condition, string op)
    {
        Lint($$"""
              x.y: { scope: project, default: o, options: { o: { tier: supported, requires: ["{{condition}}"] } } }
              x.z: { scope: project, multi: true, default: [p], options: { p: { tier: supported } } }
            """).ShouldBe([$"x.y=o: condition '{condition}' uses '{op}' on multi-valued x.z; use has."]);
    }

    [Fact]
    public void A_dimension_requirement_naming_an_unknown_dimension_is_reported()
    {
        Lint("""
              x.y: { scope: project, requires: ["a.b == c"], default: o, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y requires: condition 'a.b == c' names unknown dimension 'a.b'."]);
    }

    [Fact]
    public void A_dimension_requirement_with_the_wrong_operator_is_reported()
    {
        Lint("""
              x.y: { scope: project, requires: ["x.z has p"], default: o, options: { o: { tier: supported } } }
              x.z: { scope: project, default: p, options: { p: { tier: supported } } }
            """).ShouldBe(["x.y requires: condition 'x.z has p' uses 'has' on single-valued x.z; use ==, != or in."]);
    }

    [Fact]
    public void A_multi_valued_dimension_may_require_one_of_its_own_options()
    {
        Lint("""
              x.y: { scope: module, multi: true, requires: ["x.y has o"], default: [o], options: { o: { tier: supported }, p: { tier: supported } } }
            """).ShouldBeEmpty();
    }

    [Fact]
    public void A_single_valued_dimension_requiring_its_own_value_is_reported()
    {
        Lint("""
              x.y: { scope: project, requires: ["x.y == o"], default: o, options: { o: { tier: supported }, p: { tier: supported } } }
            """).ShouldBe(["x.y requires: condition 'x.y == o' refers to its own single-valued dimension; remove the options it refuses instead."]);
    }

    [Fact]
    public void A_profile_breaking_a_dimension_requirement_is_reported_with_its_name()
    {
        Lint(
            """
              x.y: { scope: module, multi: true, requires: ["x.y has o"], default: [o], options: { o: { tier: supported }, p: { tier: supported } } }
            """,
            "{ only-p: { x.y: [p] } }").ShouldBe(["profile 'only-p': module defaults: x.y requires x.y has o, but x.y is p."]);
    }

    /// <summary>The cycle check reports a self-reference as a cycle of one; the linter must not report it a second time.</summary>
    [Fact]
    public void An_active_when_on_its_own_dimension_is_reported_once()
    {
        Lint("""
              x.y: { scope: project, active-when: "x.y == o", default: o, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y active-when: condition 'x.y == o' refers to its own dimension."]);
    }

    [Fact]
    public void The_cycle_check_reports_an_active_when_on_its_own_dimension_as_a_cycle_of_one()
    {
        var catalog = CatalogReader.Read(
            new StringReader("""
                version: 1
                profiles: {}
                dimensions:
                  x.y: { scope: project, active-when: "x.y == o", default: o, options: { o: { tier: supported } } }
                """),
            "test.yaml");

        ActiveWhenCycles.Find(catalog).ShouldBe(["x.y active-when: condition 'x.y == o' refers to its own dimension."]);
    }

    [Fact]
    public void An_active_when_cycle_across_two_dimensions_is_reported_once_with_the_cycle_named()
    {
        Lint("""
              x.a: { scope: project, active-when: "x.b == on", default: on, options: { on: { tier: supported } } }
              x.b: { scope: project, active-when: "x.a == on", default: on, options: { on: { tier: supported } } }
            """).ShouldBe(["x.a active-when: cycle x.a -> x.b -> x.a; each dimension is active only if the next one is, so none can be decided."]);
    }

    [Fact]
    public void An_active_when_cycle_across_three_dimensions_is_reported_once_with_the_cycle_named()
    {
        Lint("""
              x.a: { scope: project, active-when: "x.b == on", default: on, options: { on: { tier: supported } } }
              x.b: { scope: project, active-when: "x.c == on", default: on, options: { on: { tier: supported } } }
              x.c: { scope: project, active-when: "x.a == on", default: on, options: { on: { tier: supported } } }
            """).ShouldBe(["x.a active-when: cycle x.a -> x.b -> x.c -> x.a; each dimension is active only if the next one is, so none can be decided."]);
    }

    [Fact]
    public void A_dimension_whose_active_when_leads_into_a_cycle_does_not_report_it_again()
    {
        Lint("""
              x.a: { scope: project, active-when: "x.b == on", default: on, options: { on: { tier: supported } } }
              x.b: { scope: project, active-when: "x.c == on", default: on, options: { on: { tier: supported } } }
              x.c: { scope: project, active-when: "x.b == on", default: on, options: { on: { tier: supported } } }
            """).ShouldBe(["x.b active-when: cycle x.b -> x.c -> x.b; each dimension is active only if the next one is, so none can be decided."]);
    }

    [Fact]
    public void An_active_when_chain_without_a_cycle_is_not_reported()
    {
        Lint("""
              x.a: { scope: project, active-when: "x.b == on", default: on, options: { on: { tier: supported } } }
              x.b: { scope: project, active-when: "x.c == on", default: on, options: { on: { tier: supported } } }
              x.c: { scope: project, default: on, options: { on: { tier: supported } } }
            """).ShouldBeEmpty();
    }

    [Fact]
    public void A_default_that_is_not_an_option_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: z, options: { o: { tier: supported } } }
            """).ShouldBe(["x.y: default 'z' is not an option."]);
    }

    [Fact]
    public void A_single_valued_dimension_with_several_defaults_is_reported()
    {
        Lint("""
              x.y: { scope: project, default: [o, p], options: { o: { tier: supported }, p: { tier: supported } } }
            """).ShouldBe(["x.y: default has 2 values, but the dimension is single-valued."]);
    }

    [Fact]
    public void A_dimension_without_options_is_reported()
    {
        Lint("""
              x.y: { scope: project, options: {} }
            """).ShouldBe(["x.y: has no options."]);
    }

    [Fact]
    public void An_invalid_profile_is_reported_with_its_name()
    {
        Lint(
            """
              x.y: { scope: project, default: o, options: { o: { tier: supported }, p: { tier: supported, requires: ["x.z == q"] } } }
              x.z: { scope: project, default: r, options: { q: { tier: supported }, r: { tier: supported } } }
            """,
            "{ broken: { x.y: p } }")
            .ShouldBe(["profile 'broken': x.y=p requires x.z == q, but x.z is r."]);
    }

    [Fact]
    public void A_profile_that_does_not_resolve_is_reported_with_its_name()
    {
        Lint(
            """
              x.y: { scope: project, default: o, options: { o: { tier: supported } } }
            """,
            "{ broken: { x.y: nope } }")
            .ShouldBe(["profile 'broken': 'nope' is not an option of x.y; options: o."]);
    }
}
