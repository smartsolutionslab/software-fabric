## Assertions: Shouldly

- Assert with Shouldly: `result.ShouldBe(expected)`, `items.ShouldContain(x)`, `Should.Throw<T>(() => ...)`. The framework's `Assert` does not compile in tests.
- Never reach an assertion through `?.` or `?[`: `me?.Name.ShouldBe("developer")` asserts nothing when `me` is null, and the test passes. Assert the value first, `me.ShouldNotBeNull().Name.ShouldBe("developer")`, or put what is read through `?.` in parentheses, `(me?.Name).ShouldBe("developer")`. The architecture rule `NoAssertionIsReachedThroughANullConditional` names each one under `tests/`: as a skipped test until fabric 0.13.0, as a failure from then on.
