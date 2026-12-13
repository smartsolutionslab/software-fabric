## Assertions: AwesomeAssertions

- Assert with AwesomeAssertions: `result.Should().Be(expected)`, `items.Should().Contain(x)`, `FluentActions.Invoking(() => ...).Should().Throw<T>()`. The framework's `Assert` does not compile in tests.
- Give a reason with `because:` (`total.Should().Be(42, because: "...")`); naming the argument keeps it from being taken as another expected item.
- Need the asserted value (the single item, the exception)? End with `.Value()`, not `.Which`, so the line also stands as a statement.
- Never reach an assertion through `?.` or `?[`: `me?.Name.Should().Be("developer")` asserts nothing when `me` is null, and the test passes. Assert the value first, `me.Should().BeOfType<Me>().Value().Name.Should().Be("developer")` (`NotBeNull().And.Value()` keeps the type only of a string and the other types AwesomeAssertions has assertions for), or put what is read through `?.` in parentheses, `(me?.Name).Should().Be("developer")`. The architecture rule `NoAssertionIsReachedThroughANullConditional` names each one under `tests/`: as a skipped test until fabric 0.13.0, as a failure from then on.
