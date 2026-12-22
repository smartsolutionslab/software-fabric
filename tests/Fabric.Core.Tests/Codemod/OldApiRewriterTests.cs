using Fabric.Core.Codemod;

namespace Fabric.Core.Tests.Codemod;

/// <summary>
/// The codemod of ADR-0016 C5 (#921): the three shapes of code written for <c>typed-outcomes</c> and <c>option</c>, and
/// the <c>Option&lt;T&gt;</c> signatures, each rewritten where the sources decide what it means, and left and named where
/// they do not.
/// </summary>
public sealed class OldApiRewriterTests
{
    private const string Path = "src/Modules/Billing/Billing.Application/Payments.cs";

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Net;
        using System.Threading.Tasks;

        namespace Shop.Modules.Billing;

        public sealed record Invoice(string Number, int Total);
        public sealed record NotFound() : ApiError("billing.not-found", "No such invoice.", HttpStatusCode.NotFound);
        public sealed record Paid() : DomainError("billing.paid", "It is paid already.");
        public interface IInvoices { Task<Invoice?> FindAsync(int id); }

        public sealed class Payments(IInvoices invoices)
        {
            private static Result<int, DomainError> Pay(bool paid) => paid ? new Paid() : 1;
            private static Result<Invoice> Find(bool any) => any ? new Invoice("1", 1) : new NotFound();
            private readonly IInvoices invoices = invoices;

        """;

    [Theory]
    // return Success(x), return Failure(e)
    [InlineData("Result<int> A() { return Success(1); }", "Result<int> A() { return 1; }")]
    [InlineData("Result<int> A() { return Failure(new NotFound()); }", "Result<int> A() { return new NotFound(); }")]
    [InlineData("Result<int> A() => Success(1 + 2);", "Result<int> A() => 1 + 2;")]
    [InlineData("async Task<Result<Unit>> A() { await Task.Yield(); return Success(Unit.Value); }", "async Task<Result<Unit>> A() { await Task.Yield(); return Unit.Value; }")]
    [InlineData("Result<int> A(bool b) { return b ? Success(1) : Failure(new NotFound()); }", "Result<int> A(bool b) { return b ? 1 : new NotFound(); }")]
    [InlineData("Result<int> A(bool b) => b switch { true => Success(1), _ => Failure(new NotFound()) };", "Result<int> A(bool b) => b switch { true => 1, _ => new NotFound() };")]
    [InlineData("Task<Result<int>> A() => Task.FromResult<Result<int>>(Success(1));", "Task<Result<int>> A() => Task.FromResult<Result<int>>(1);")]
    [InlineData("Result<int, DomainError> A() { return Failure<DomainError>(new Paid()); }", "Result<int, DomainError> A() { return new Paid(); }")]
    [InlineData("Result<int, ApiError> A() { return Result<int, ApiError>.Failure(new NotFound()); }", "Result<int> A() { return new NotFound(); }")]
    [InlineData("async Task<Result<int, ApiError>> A() { await Task.Yield(); return Result<int, ApiError>.Success(1); }", "async Task<Result<int>> A() { await Task.Yield(); return 1; }")]
    // if (r.IsFailure) return Failure(r.Error)
    [InlineData("Result<int> A() { var r = Find(true); if (r.IsFailure) return Failure(r.Error); return Success(1); }", "Result<int> A() { var r = Find(true); if (r is ApiError error) return error; return 1; }")]
    [InlineData("Result<int> A() { var r = Find(true); if (r.IsFailure) { return Failure(r.Error); } return Success(1); }", "Result<int> A() { var r = Find(true); if (r is ApiError error) { return error; } return 1; }")]
    [InlineData("Result<int> A() { var r = Pay(true); if (r.IsFailure) return Failure(ApiError.From(r.Error, HttpStatusCode.Conflict)); return Success(1); }", "Result<int> A() { var r = Pay(true); if (r is DomainError error) return ApiError.From(error, HttpStatusCode.Conflict); return 1; }")]
    [InlineData("Result<int> A() { var r = Pay(true); if (r.IsFailure) return Failure(new NotFound()); return Success(1); }", "Result<int> A() { var r = Pay(true); if (r is DomainError) return new NotFound(); return 1; }")]
    [InlineData("Result<int> A() { var r = Find(true); if (r.IsFailure) return Failure(r.Error); var s = Find(false); if (s.IsFailure) return Failure(s.Error); return Success(1); }", "Result<int> A() { var r = Find(true); if (r is ApiError error) return error; var s = Find(false); if (s is ApiError sError) return sError; return 1; }")]
    // if (!o.HasValue) return ...; o.Value
    [InlineData("async Task<Result<int>> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) return Failure(new NotFound()); return Success(o.Value.Total); }", "async Task<Result<int>> A() { var o = await invoices.FindAsync(1); if (o is not { } oValue) return new NotFound(); return oValue.Total; }")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) throw new Exception(); return 1; }", "async Task<int> A() { var o = await invoices.FindAsync(1); if (o is null) throw new Exception(); return 1; }")]
    [InlineData("int A(Option<Invoice> o) { if (!o.HasValue) { return 0; } var twice = o.Value.Total * 2; return twice + o.Value.Total; }", "int A(Invoice? o) { if (o is not { } oValue) { return 0; } var twice = oValue.Total * 2; return twice + oValue.Total; }")]
    [InlineData("int A(Option<int> o, int oValue) { if (!o.HasValue) return oValue; return o.Value; }", "int A(int? o, int oValue) { if (o is not { } oValue2) return oValue; return oValue2; }")]
    [InlineData("int A(Option<int> o) { if (!o.HasValue) return 0; if (!o.HasValue) return 1; return o.Value; }", "int A(int? o) { if (o is not { } oValue) return 0; if (o is null) return 1; return oValue; }")]
    // what stands beside them, and reads as before
    [InlineData("int A(Option<Counter> o) { if (!o.HasValue) return 0; o.Value.Next(); return o.Value.Next(); } struct Counter { private int at; public int Next() => ++at; }", "int A(Counter? o) { if (!o.HasValue) return 0; o.Value.Next(); return o.Value.Next(); } struct Counter { private int at; public int Next() => ++at; }")]
    [InlineData("string A(Option<int> o) { if (!o.HasValue) return \"\"; return nameof(o.Value); }", "string A(int? o) { if (o is null) return \"\"; return nameof(o.Value); }")]
    [InlineData("string A() { var r = Find(true); if (r.IsFailure) return nameof(r.Error); return \"\"; }", "string A() { var r = Find(true); if (r is ApiError) return nameof(r.Error); return \"\"; }")]
    [InlineData("int A(Option<int> o) { if (!/* why */o.HasValue) return 0; return o.Value; }", "int A(int? o) { if (!/* why */o.HasValue) return 0; return o.Value; }")]
    [InlineData("interface INumbered { } sealed record Numbered : INumbered; Result<INumbered, DomainError> A() { return Success<INumbered>(new Numbered()); }", "interface INumbered { } sealed record Numbered : INumbered; Result<INumbered, DomainError> A() { return new Numbered(); }")]
    // Result<T, ApiError> signatures, with the factory calls that name ApiError
    [InlineData("int A() { var r = Result<int, ApiError>.Success(1); return 1; }", "int A() { var r = (Result<int>)1; return 1; }")]
    [InlineData("interface IFind { Task<Result<Invoice, ApiError>> FindAsync(int id); } sealed class Finder : IFind { public Task<Result<Invoice, ApiError>> FindAsync(int id) => Task.FromResult(Result<Invoice, ApiError>.Failure(new NotFound())); }", "interface IFind { Task<Result<Invoice>> FindAsync(int id); } sealed class Finder : IFind { public Task<Result<Invoice>> FindAsync(int id) => Task.FromResult((Result<Invoice>)new NotFound()); }")]
    [InlineData("abstract class Base { public abstract Result<int, ApiError> Get(); } sealed class Derived : Base { public override Result<int, ApiError> Get() { return Success(1); } } Result<int, ApiError> A(Base b) => b.Get();", "abstract class Base { public abstract Result<int> Get(); } sealed class Derived : Base { public override Result<int> Get() { return 1; } } Result<int> A(Base b) => b.Get();")]
    [InlineData("void A(int b) { var r = Result<int, ApiError>.Success(b + 1); if (r.IsSuccess) r = Result<int, ApiError>.Failure(new NotFound()); }", "void A(int b) { var r = (Result<int>)(b + 1); if (r.IsSuccess) r = (Result<int>)new NotFound(); }")]
    [InlineData("bool A() => Kernel.Result<int, ApiError>.Success(1).IsSuccess;", "bool A() => ((Kernel.Result<int>)1).IsSuccess;")]
    [InlineData("static Result<T, ApiError> Same<T>(Result<T, ApiError> r) where T : notnull => r; Result<int, ApiError> A() => Same<int>(1); Result<string, ApiError> B() => Same<string>(\"\");", "static Result<T> Same<T>(Result<T> r) where T : notnull => r; Result<int> A() => Same<int>(1); Result<string> B() => Same<string>(\"\");")]
    [InlineData("int A(Result<int, ApiError> r) => r.Match(value => value, error => 0); string B(Result<int, ApiError> r) => r is ApiError error ? error.Code : \"\";", "int A(Result<int> r) => r.Match(value => value, error => 0); string B(Result<int> r) => r is ApiError error ? error.Code : \"\";")]
    [InlineData("Result<int, ApiError> A() => 1; Result<int> B() { var r = A(); if (r.IsFailure) return Failure(r.Error); return Success(1); }", "Result<int> A() => 1; Result<int> B() { var r = A(); if (r is ApiError error) return error; return 1; }")]
    [InlineData("static Result<int, ApiError> Get(object b) => 1; async Task A() { var r = Get(Package.Current); await Task.Yield(); r.IsSuccess.ToString(); r.Error.ToString(); }", "static Result<int> Get(object b) => 1; async Task A() { var r = Get(Package.Current); await Task.Yield(); r.IsSuccess.ToString(); r.Error.ToString(); }")]
    // Option<T> signatures
    [InlineData("Option<Invoice> A(bool any) { if (any) return Option<Invoice>.Some(new Invoice(\"1\", 1)); return Option<Invoice>.None; }", "Invoice? A(bool any) { if (any) return new Invoice(\"1\", 1); return null; }")]
    [InlineData("async Task<Option<int>> A() { await Task.Yield(); return Option<int>.None; }", "async Task<int?> A() { await Task.Yield(); return null; }")]
    [InlineData("Task<Option<Invoice>> A() => Task.FromResult(Option<Invoice>.None);", "Task<Invoice?> A() => Task.FromResult((Invoice?)null);")]
    [InlineData("Task<Option<int>> A(int a) => Task.FromResult(Option<int>.Some(a + 1));", "Task<int?> A(int a) => Task.FromResult((int?)(a + 1));")]
    [InlineData("int A() => Pick(Option<int>.Some(1)); int Pick(Option<int> x) => 1;", "int A() => Pick(1); int Pick(int? x) => 1;")]
    [InlineData("int A() => Pick(Option<int>.Some(1)); int Pick(Option<int> x) => 1; int Pick(int x) => 2;", "int A() => Pick((int?)1); int Pick(int? x) => 1; int Pick(int x) => 2;")]
    [InlineData("void A(IReadOnlyList<Kernel.Option<Invoice>> all) { Option<Invoice> first = Option<Invoice>.None; foreach (var one in all) { if (one.HasValue) first = one; } }", "void A(IReadOnlyList<Invoice?> all) { Invoice? first = null; foreach (var one in all) { if (one.HasValue) first = one; } }")]
    [InlineData("private Option<int> last = Option<int>.None; public Option<int> A() { last = Option<int>.None; return last; }", "private int? last; public int? A() { last = null; return last; }")]
    [InlineData("Option<Invoice> Last { get; set; } = Option<Invoice>.None;", "Invoice? Last { get; set; }")]
    [InlineData("const int X = 1; void A(int b) { Option<int> last = Option<int>.None; if (b > 0) last = Option<int>.Some(b); }", "const int X = 1; void A(int b) { int? last = null; if (b > 0) last = b; }")]
    [InlineData("Option<TItem> A<TItem>(List<TItem> all) where TItem : class => all.Count == 0 ? Option<TItem>.None : Option<TItem>.Some(all[0]);", "TItem? A<TItem>(List<TItem> all) where TItem : class => all.Count == 0 ? null : all[0];")]
    public void Rewrites_what_the_sources_decide(string old, string expected)
    {
        var rewriting = Rewrite(old);

        Member(rewriting).ShouldBe(expected);
    }

    [Theory]
    // Results
    [InlineData("Result<int> A() { return Success<int>(new()); }", "has no type of its own")]
    [InlineData("Task<long> A() => Task.FromResult(Success<long>(1));", "gives its value the type long")]
    [InlineData("string A() => Pick(Success<object>(\"x\")); static string Pick(object any) => \"object\"; static string Pick(string text) => \"string\";", "gives its value the type object")]
    [InlineData("Result<object> A() { return Success<object>(new NotFound()); }", "gives its value the type object")]
    [InlineData("Func<object> A() => () => { return Success<object>(\"x\"); };", "gives its value the type object")]
    [InlineData("int A() { var r = Find(true); if (r/* why */.IsFailure) return 0; return 1; }", "comment")]
    [InlineData("ApiError? A() { var r = Find(true); if (r.IsFailure) return r/* why */.Error; return null; }", "comment")]
    [InlineData("Result<object, ApiError> A() { return Result<object, ApiError>.Success(1); }", "could be either case")]
    [InlineData("Result<int> A() { return Success(/* the total */ 1); }", "comment")]
    [InlineData("int A() { var r = Find(true); if (r.IsFailure) { Console.WriteLine(r.Error); return 0; } return 1; }", "r.IsFailure")]
    [InlineData("int A() { var r = Find(true); return r.IsFailure ? 0 : 1; }", "r.IsFailure")]
    [InlineData("int A() { if (Find(true).IsFailure) return 0; return 1; }", "Find(true).IsFailure")]
    [InlineData("int A(Result<object, ApiError> r) { if (r.IsFailure) return 0; return 1; }", "could be either case")]
    [InlineData("int A<TValue>(Result<TValue> r) where TValue : notnull { if (r.IsFailure) return 0; return 1; }", "could be either case")]
    [InlineData("int A() { var r = Pay(true); return r.Value; }", "r.Value")]
    // Absence
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (o.HasValue) return o.Value.Total; return 0; }", "o.HasValue")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) return 0; o = null; return o.Value.Total; }", "assigned again")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) o = new Invoice(\"\", 1); return o.Value.Total; }", "does not leave")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o/* why */.HasValue) return 0; return o.Value.Total; }", "comment")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) return 0; return o/* why */.Value.Total; }", "comment")]
    [InlineData("Option<int> A() => Option<int>/* reason */.None;", "comment")]
    [InlineData("bool A(Found? o) { if (!o.HasValue) return false; return true; } sealed class Found : PackageOptional;", "derives from a type of a package")]
    // what would mean something else rewritten, or may
    [InlineData("string A(Option<int> o) => Pick(o); string Pick<T>(T x) => \"generic\"; string Pick(int? x) => \"nullable\";", "`Pick` would mean another member")]
    [InlineData("void A(Option<int> o) => Missing.Send(o);", "code this command does not read")]
    [InlineData("void A(Option<Invoice> o) => Missing.Send(Task.FromResult(o));", "code this command does not read")]
    [InlineData("int A(Taker t, Option<int> o) => t.Take(o); public sealed class Taker : PackageTaker { public int Take(int? x) => 1; }", "code this command does not read")]
    [InlineData("Found A(Option<Found> o) => o.Value; public sealed class Found : PackageOptional;", "derives from a type of a package")]
    [InlineData("T A<T>(Option<T> o) where T : PackageOptional => o.Value;", "derives from a type of a package")]
    [InlineData("ApiError? A(Result<int> r, Result<int> other) { if (r.IsFailure) return ((r = other), r.Error).Item2; return null; }", "assigned again")]
    [InlineData("ApiError? A(Result<int> r, Result<int> other) { int n; if (r.IsFailure) return F(() => { ((r, n), _) = ((other, 1), 2); }, r.Error); return null; } static ApiError? F(Action a, ApiError e) => e;", "assigned again")]
    [InlineData("ApiError? A(ref Result<int> r) { if (r.IsFailure) return r.Error; return null; }", "may change elsewhere")]
    [InlineData("sealed class Late(Result<int> r) { public ApiError? A() { if (r.IsFailure) return r.Error; return null; } public void B() => r = 1; }", "may change elsewhere")]
    [InlineData("sealed class Late(Invoice? o) { public int A() { if (!o.HasValue) return 0; return o.Value.Total; } public void B() => o = null; }", "may change elsewhere")]
    // what is written to, in any form, between the guard and the read
    [InlineData("int A(Count? o) { if (!o.HasValue) return 0; o++; return o.Value.Total; } sealed record Count(int Total) { public static Count operator ++(Count x) => new(x.Total + 1); }", "assigned again")]
    [InlineData("int A(Count? o) { if (!o.HasValue) return 0; --o; return o.Value.Total; } sealed record Count(int Total) { public static Count operator --(Count x) => new(x.Total - 1); }", "assigned again")]
    [InlineData("int A(Invoice? o) { if (!o.HasValue) return 0; Swap(ref o!); return o.Value.Total; } static void Swap(ref Invoice x) { x = new Invoice(\"\", 2); }", "assigned again")]
    [InlineData("int A(Count? o) { if (!o.HasValue) return 0; o += 1; return o.Value.Total; } sealed record Count(int Total) { public static Count operator +(Count? x, int y) => new(y); }", "assigned again")]
    [InlineData("ApiError? A(Result<int> r) { if (r.IsFailure) return Other(r.Refill(), r.Error); return null; } static ApiError? Other(int x, ApiError e) => e; } public static class Refills { public static int Refill(this ref Result<int> r) { r = 1; return 0; }", "assigned again")]
    // a call or name that a package's code may answer
    [InlineData("sealed class Late : PackageBase { public object A() => Success(1); }", "may be a member of a type of a package")]
    // what the build refuses
    [InlineData("private Option<int> last = Option<int>.None; public bool Has() => last.HasValue;", "CS0649")]
    [InlineData("void A() { Option<int> last = Option<int>.None; }", "CS0219")]
    // the rest of the old API, however it is reached
    // Result<T, ApiError>, where something needs that type or the sources do not show all that uses it
    [InlineData("Result<int, ApiError> A() => 1; int B() => A().Value;", "is an `object?` on `Result<int>`, so `Result<int, ApiError>` stays")]
    [InlineData("int A(Result<int, ApiError> r) => r is { IsFailure: true } ? 0 : r.Value;", "so `Result<int, ApiError>` stays")]
    [InlineData("void A(Result<int, ApiError> r) { object o = r; }", "is passed on as object, so `Result<int, ApiError>` stays")]
    [InlineData("string A(Result<int, ApiError> r) => $\"{r}\";", "so `Result<int, ApiError>` stays")]
    [InlineData("bool A(object o) => o is Result<int, ApiError>;", "needs the type itself, so `Result<int, ApiError>` stays")]
    [InlineData("Type A() => typeof(Result<int, ApiError>[]);", "needs the type itself, so `Result<int, ApiError>` stays")]
    [InlineData("Type A() => typeof(Task<Result<int, ApiError>>);", "needs the type itself, so `Result<int, ApiError>` stays")]
    [InlineData("bool A(object o) => o is List<Result<int, ApiError>>;", "needs the type itself, so `Result<int, ApiError>` stays")]
    [InlineData("bool A(object o) => o is Result<int, ApiError>[] { Length: 1 };", "needs the type itself, so `Result<int, ApiError>` stays")]
    [InlineData("static Result<int, ApiError> Get(int a, object b) => a; static Result<string, ApiError> Get(int a, string b) => b; void A() { var r = Get(1, Package.Current); r.Value.ToString(); }", "comes from a call this command cannot read, so `Result<int, ApiError>` stays")]
    [InlineData("static bool Failed<T>(Result<T, ApiError> r) where T : notnull => r.IsFailure; bool A() { var r = Package.Ask(); return Failed(r); }", "comes from a call this command cannot read, so `Result<T, ApiError>` stays")]
    [InlineData("interface IFind { Result<int, ApiError> Find(); } int A() { var find = Package.For<IFind>(); return find.Find().Value; }", "comes from a call this command cannot read, so `Result<int, ApiError>` stays")]
    [InlineData("interface IQuery<T> { } sealed record Count : IQuery<Result<int, ApiError>>; int A() { var dispatcher = Package.For<string>(); return dispatcher.Ask(new Count()).Value; }", "comes from a call this command cannot read, so `Result<int, ApiError>` stays")]
    [InlineData("bool A() { Result<int, ApiError> r = default; return r.IsSuccess; }", "holds neither case, so `Result<int, ApiError>` stays")]
    [InlineData("private Result<int, ApiError> last; public Result<int, ApiError> A() => last; public void B() => last = 1;", "holds neither case, so `Result<int, ApiError>` stays")]
    [InlineData("Result<object, ApiError> A() => new object();", "could be either case, so `Result<object, ApiError>` stays")]
    [InlineData("void A(Result<int, ApiError> r) => Package.Use(r);", "is given to code this command does not read, so `Result<int, ApiError>` stays")]
    [InlineData("Result<int, ApiError> A(int b) => b; void B() => A(1).ShouldBe(A(2));", "is given to code this command does not read, so `Result<int, ApiError>` stays")]
    [InlineData("Result<Package, ApiError> A() => throw new Exception();", "holds a type of a package, which this command does not read, so `Result<Package, ApiError>` stays")]
    [InlineData("Result<long, ApiError> A() { var r = Result<long, ApiError>.Success(1); return r; }", "is not proven to be the same case of the result, so `Result<long, ApiError>` stays")]
    [InlineData("static Result<T, ApiError> Same<T>(Result<T, ApiError> r) where T : notnull => r; int A() => Same<int>(1).Value; Result<string, ApiError> B() => Same<string>(\"\");", "`Result<string, ApiError>` stays with `Result<int, ApiError>`")]
    [InlineData("Result<int, DomainError> A() => 1; Result<int, ApiError> B() => A().Match<Result<int, ApiError>>(v => v, e => new NotFound()); Result<int, TError> C<TError>(Result<int, TError> r) where TError : ApiError => r; void D() => C(B());", "would not compile")]
    [InlineData("Func<int, Result<int, ApiError>> A() => Result<int, ApiError>.Success;", "Result<int, ApiError>.Success")]
    [InlineData("Func<int, int> A() => Success;", "`Success`")]
    [InlineData("bool? A(Result<int>? r) => r?.IsFailure;", "IsFailure")]
    [InlineData("bool A(Result<int> r) => r is FailureOutcome<ApiError>;", "`FailureOutcome<ApiError>`")]
    [InlineData("SuccessOutcome<int> A() => new(1);", "`SuccessOutcome<int>`")]
    [InlineData("object A() => Shop.Kernel.Outcome.Success(1);", "`Shop.Kernel.Outcome`")]
    [InlineData("bool A(Option<Invoice> o) => Is<Some<Invoice>>(o); static bool Is<T>(object o) => o is T;", "`Some<Invoice>`")]
    [InlineData("string A() => nameof(Option<Invoice>);", "nameof(Option<Invoice>)")]
    [InlineData("int A(Option<Invoice> o) => o.Match(some => some.Total, () => 0);", "o.Match")]
    [InlineData("bool A(Option<Invoice> o, Option<Invoice> p) => o == p;", "o == p")]
    [InlineData("string A(Option<Invoice> o) => $\"{o}\";", "o")]
    [InlineData("object A(Option<Invoice> o) => o;", "o")]
    [InlineData("bool A(Held h) => h is { Found: { HasValue: false } }; record Held(Option<Invoice> Found);", "{ HasValue: false }")]
    [InlineData("int A(Held? h) => (h?.Found).HasValue ? 1 : 0; record Held(Option<Invoice> Found);", "h?.Found")]
    [InlineData("Type A() => typeof(Option<Invoice>);", "typeof(Option<Invoice>)")]
    [InlineData("Option<TItem> A<TItem>() where TItem : notnull => Option<TItem>.None;", "TItem")]
    [InlineData("Func<Invoice, Option<Invoice>> A() => Option<Invoice>.Some;", "Option<Invoice>.Some")]
    public void Leaves_what_they_do_not_and_says_where_and_why(string old, string reason)
    {
        var rewriting = Rewrite(old);

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == Path && use.Line == Lines(Header) + 1 && use.Reason.Contains(reason, StringComparison.Ordinal), string.Join('\n', rewriting.Left));
    }

    [Fact]
    public void An_option_whose_own_value_the_rewritten_code_would_read_instead_stays_an_option()
    {
        const string old = "string A(Option<SampleName> o) { var name = o.HasValue ? o.Value : new SampleName(\"\"); return name.Value; } public sealed record SampleName(string Value);";

        var rewriting = Rewrite(old);

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("SampleName", StringComparison.Ordinal) && use.Reason.Contains("own Value", StringComparison.Ordinal));
    }

    [Fact]
    public void One_use_it_cannot_rewrite_keeps_every_option_of_that_type_and_no_other()
    {
        var rewriting = Rewrite("Option<Invoice> A() => Option<Invoice>.None; int B() => A().Match(some => some.Total, () => 0); Option<int> C() => Option<int>.None;");

        Member(rewriting).ShouldBe("Option<Invoice> A() => Option<Invoice>.None; int B() => A().Match(some => some.Total, () => 0); int? C() => null;");
    }

    [Fact]
    public void A_rewrite_that_would_not_compile_is_taken_back_and_named_with_the_compilers_error()
    {
        const string old = "interface IFinds<TItem> where TItem : notnull { Option<TItem> Find(); } sealed class Finds : IFinds<Invoice> { public Option<Invoice> Find() => Option<Invoice>.None; } Option<int> C() => Option<int>.None;";

        var rewriting = Rewrite(old);

        Member(rewriting).ShouldBe(old.Replace("Option<int> C() => Option<int>.None;", "int? C() => null;", StringComparison.Ordinal));
        rewriting.Left.ShouldContain(use => use.Reason.Contains("CS0738", StringComparison.Ordinal) && use.Reason.Contains("Option<Invoice>", StringComparison.Ordinal));
    }

    [Fact]
    public void A_rewrite_that_repairs_one_error_and_brings_another_of_its_kind_is_taken_back()
    {
        const string old = "interface IFinds<TItem> where TItem : notnull { Option<TItem> Find(); } sealed class Finds : IFinds<Invoice> { public Option<Invoice> Find() => Option<Invoice>.None; } interface ILooks { Invoice? Look(); } sealed class Looks : ILooks { public Option<Invoice> Look() => Option<Invoice>.None; }";

        var rewriting = Rewrite(old);

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("CS0738", StringComparison.Ordinal) && use.Reason.Contains("IFinds<Invoice>", StringComparison.Ordinal));
    }

    [Fact]
    public void Options_that_code_a_compilation_symbol_switches_off_may_use_stay()
    {
        const string old = "Option<int> A()\n{\n#if DEBUG\nreturn Option<int>.Some(1);\n#else\nreturn Option<int>.None;\n#endif\n}\nOption<Invoice> B() => Option<Invoice>.None;";
        var other = new SourceFile("src/Other.cs", "namespace Shop.Modules.Billing; class Other { Option<long> A() => Option<long>.None; Option<string> B() => Option<string>.None; }", Editable: true);
        var named = new SourceFile("src/Third.cs", "namespace Shop.Modules.Billing;\n#if DEBUG\nclass Third { Option< long > A() => new Other().A(); }\n#endif\n", Editable: true);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, File(old), other, named]));

        rewriting.Changed.ShouldHaveSingleItem().Text.ShouldBe("namespace Shop.Modules.Billing; class Other { Option<long> A() => Option<long>.None; string? B() => null; }");
        rewriting.Left.ShouldContain(use => use.Path == Path && use.Reason.Contains("compilation symbol", StringComparison.Ordinal) && use.Reason.Contains("Option<int>", StringComparison.Ordinal));
        rewriting.Left.ShouldContain(use => use.Path == named.Path && use.Reason.Contains("Option<long>", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("class Third { Option<global::Shop.Modules.Billing.Invoice> A() => new Payments(null!).Read(); }")]
    [InlineData("class Third { Option<Renamed> A() => new Payments(null!).Other(); }")]
    [InlineData("class Third { int A() => new Payments(null!).Read().Match(some => some.Total, () => 0); }")]
    public void Options_stay_that_switched_off_code_of_another_file_reaches_by_name(string inactive)
    {
        var other = new SourceFile("src/Third.cs", $"namespace Shop.Modules.Billing;\n#if DEBUG\n{inactive}\n#endif\n", Editable: true);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, other, File("public Option<Invoice> Read() => Option<Invoice>.None;")]));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == other.Path && use.Reason.Contains("Option<Invoice>", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ApiError? A(Result<int> r)\n{\nif (r.IsFailure) return r.Error;\n#if DEBUG\nr = 1;\n#endif\nreturn null;\n}")]
    [InlineData("int A(Invoice? o)\n{\nif (!o.HasValue) return 0;\n#if DEBUG\no = null;\n#endif\nreturn o.Value.Total;\n}")]
    public void A_guard_beside_switched_off_code_stays_since_that_may_assign_what_it_checked(string old)
    {
        var rewriting = Rewrite(old);

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("switched off", StringComparison.Ordinal));
    }

    [Fact]
    public void A_method_of_the_kernel_that_only_looks_like_the_old_factory_is_still_called()
    {
        var telemetry = new SourceFile("src/Kernel/Telemetry.cs", "namespace Shop.Kernel; public static class Telemetry { public static T Success<T>(T value) where T : notnull { System.Console.WriteLine(value); return value; } }", Editable: false);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, telemetry, File("Result<int> A() { return Telemetry.Success(1); }")]));

        rewriting.Changed.ShouldBeEmpty();
    }

    [Fact]
    public void An_error_that_was_there_before_does_not_keep_a_rewrite_that_moves_it()
    {
        var rewriting = Rewrite("Option<Invoice> A() => Option<Invoice>.None; Missing B() => new Missing(); Result<int> C() { return Success(1); } Missing D() => new Missing();");

        Member(rewriting).ShouldBe("Invoice? A() => null; Missing B() => new Missing(); Result<int> C() { return 1; } Missing D() => new Missing();");
        rewriting.Left.ShouldBeEmpty();
    }

    [Fact]
    public void A_second_run_changes_nothing_and_leaves_the_same_uses()
    {
        const string old = "Result<int> A(Option<Invoice> o) { var r = Find(true); if (r.IsFailure) return Failure(r.Error); if (!o.HasValue) return Failure(new NotFound()); return Success(o.Value.Total); } bool B() => Find(true).IsFailure; int C(Option<int> o) => o.Match(some => some, () => 0);";

        var first = Rewrite(old);
        var second = OldApiRewriter.Rewrite(Request([Kernel, .. first.Changed]));

        first.Changed.Count.ShouldBe(1);
        second.Changed.ShouldBeEmpty();
        second.Left.ShouldBe(first.Left);
        first.Left.Count.ShouldBe(2, string.Join('\n', first.Left));
    }

    [Fact]
    public void The_order_the_files_come_in_changes_nothing()
    {
        var files = new[] { Kernel, File("Option<Invoice> A() => Option<Invoice>.None; bool B() => Find(true).IsFailure;"), new SourceFile("src/Other.cs", "namespace Shop; class Other { bool A(Result<int> r) => r.IsFailure; Option<int> B() => Option<int>.None; }", true) };

        var forward = OldApiRewriter.Rewrite(Request(files));
        var backward = OldApiRewriter.Rewrite(Request([.. files.Reverse()]));

        forward.Changed.Count.ShouldBe(2);
        backward.Changed.ShouldBe(forward.Changed);
        backward.Left.ShouldBe(forward.Left);
    }

    [Fact]
    public void A_file_that_is_not_editable_is_not_changed_and_keeps_the_options_it_uses()
    {
        var generated = new SourceFile("src/Modules/Billing/Migrations/First.cs", "namespace Shop.Modules.Billing; class First { Option<Invoice> A() => Option<Invoice>.None; Result<int> B() { return Success(1); } }", Editable: false);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, generated, File("Option<Invoice> A() => Option<Invoice>.None;")]));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == generated.Path && use.Reason.Contains("Option<Invoice>", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_fabric_wrote_is_not_changed_and_keeps_no_option_of_the_projects()
    {
        var generated = new SourceFile("tests/Kernel/TransitionTests.cs", "namespace Shop.Tests; class TransitionTests { Option<Invoice> A() => Option<Invoice>.None; } record Invoice;", Editable: false) { WrittenByFabric = true };

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, generated, File("Option<Invoice> A() => Option<Invoice>.None;")]));

        Member(rewriting).ShouldBe("Invoice? A() => null;");
        rewriting.Left.ShouldBeEmpty();
    }

    [Fact]
    public void What_a_rewrite_leaves_of_an_option_is_named_as_it_reads_afterwards()
    {
        var rewriting = Rewrite("int A(Option<Invoice> o) => o.HasValue ? 1 : 0;");

        Member(rewriting).ShouldBe("int A(Invoice? o) => o.HasValue ? 1 : 0;");
        rewriting.Left.ShouldHaveSingleItem().Reason.ShouldStartWith("`o.HasValue` is the old API;");
    }

    private const string Log = "namespace Shop.Logging; public static class Log { public static object Success(object x) => x; }";

    [Fact]
    public void A_file_whose_own_project_gives_a_name_another_meaning_stays()
    {
        var log = new SourceFile("src/Log.cs", Log, Editable: false);
        var other = new SourceFile("src/Other/Other.cs", "namespace Shop.Other; class Other { object Run() => Success(1); }", Editable: true) { CertainUsings = ["Shop.Kernel", "static Shop.Logging.Log"] };
        var request = Request([Kernel, log, File("Result<int> A() { return Success(1); }"), other]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "static Shop.Logging.Log"] });

        Member(rewriting).ShouldBe("Result<int> A() { return 1; }");
        rewriting.Left.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            use => use.Path.ShouldBe("src/Other/Other.cs"),
            use => use.Reason.ShouldContain("`Success` means something else"));
    }

    [Fact]
    public void A_global_using_in_the_code_of_another_project_does_not_decide_what_a_name_means()
    {
        var global = new SourceFile("src/Third/Usings.cs", "global using static Shop.Kernel.ResultTransition;", Editable: true);
        var other = new SourceFile("src/Other/Other.cs", "using static Shop.Logging.Log; namespace Shop.Other; class Other { object Run() => Success(1); }", Editable: true) { CertainUsings = ["Shop.Kernel"] };

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, new SourceFile("src/Log.cs", Log, Editable: false), global, other]) with { GlobalUsings = ["Shop.Kernel"] });

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == "src/Other/Other.cs" && use.Reason.Contains("`Success` means something else", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("#if DEBUG\nusing static Shop.Logging.Log;\n#endif\n")]
    [InlineData("#if !DEBUG\nusing static Shop.Logging.Log;\n#endif\n")]
    public void A_file_whose_usings_a_compilation_symbol_decides_stays(string usings)
    {
        var text = usings + "namespace Shop.Other; class Other { Result<int> Run() { return Success(1); } Option<int> None() => Option<int>.None; }";

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, new SourceFile("src/Log.cs", Log, Editable: false), new SourceFile("src/Other.cs", text, Editable: true)]));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == "src/Other.cs" && use.Reason.Contains("compilation symbol", StringComparison.Ordinal));
    }

    [Fact]
    public void An_option_that_a_file_with_other_usings_may_use_stays()
    {
        var other = new SourceFile("src/Other/Other.cs", "namespace Shop.Other; class Other { object Run(Shop.Modules.Billing.Payments p) => Success(p.A()); }", Editable: true) { CertainUsings = ["Shop.Kernel", "static Shop.Logging.Log"] };
        var request = Request([Kernel, new SourceFile("src/Log.cs", Log, Editable: false), File("public Option<Invoice> A() => Option<Invoice>.None; public Option<int> B() => Option<int>.None;"), other]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "static Shop.Logging.Log"] });

        Member(rewriting).ShouldBe("public Option<Invoice> A() => Option<Invoice>.None; public int? B() => null;");
    }

    [Fact]
    public void A_call_stays_that_a_static_using_of_a_package_may_answer()
    {
        var request = Request([Kernel, File("Result<int> A() { return Success(1); }")]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "static Some.Package.Log"] });

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("Some.Package.Log", StringComparison.Ordinal));
    }

    [Fact]
    public void A_result_that_names_its_error_changes_in_every_file_or_in_none()
    {
        const string port = "namespace Shop.Modules.Billing; public interface IFind { Result<Invoice, ApiError> Find(); Result<int, ApiError> Count(); }";
        const string user = "namespace Shop.Modules.Billing; sealed class User { bool Run(IFind find) => find.Find().IsSuccess; int Count(IFind find) => find.Count().Value; }";
        var finder = File("sealed class Finder : IFind { public Result<Invoice, ApiError> Find() => new NotFound(); public Result<int, ApiError> Count() => 1; }");

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, finder, new SourceFile("src/IFind.cs", port, Editable: true), new SourceFile("src/User.cs", user, Editable: true)]));

        rewriting.Changed.Select(file => file.Path).ShouldBe(["src/IFind.cs", Path]);
        rewriting.Changed[0].Text.ShouldBe(port.Replace("Invoice, ApiError", "Invoice", StringComparison.Ordinal));
        rewriting.Left.ShouldContain(use => use.Path == "src/User.cs" && use.Reason.Contains("`Result<int, ApiError>` stays", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "Result<int> A() => 1; string B() => A().ToHttpResult();")]
    [InlineData(false, null)]
    public void The_http_answer_of_a_result_that_named_its_error_becomes_that_of_the_new_one_where_fabric_wrote_both(bool writtenByFabric, string? expected)
    {
        var http = new SourceFile(
            "src/Http.cs",
            """
            namespace Microsoft.AspNetCore.Http;
            public static class ResultHttpExtensions { extension<T>(Result<T> result) where T : notnull { public string ToHttpResult() => ""; } }
            public static class ResultTransitionHttpExtensions { extension<T, TError>(Result<T, TError> result) where T : notnull where TError : ApiError { public string ToHttpResult() => ""; } }
            """,
            Editable: false) { WrittenByFabric = writtenByFabric };
        var request = Request([Kernel, http, File("Result<int, ApiError> A() => 1; string B() => A().ToHttpResult();")]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "Microsoft.AspNetCore.Http"] });

        if (expected is not null)
        {
            Member(rewriting).ShouldBe(expected);
            return;
        }

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("`ToHttpResult` would mean another member", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("#if DEBUG\nnamespace Shop.Other; class Other { int Run(Shop.Modules.Billing.Payments p) => p.A().Value; }\n#endif", "switches off")]
    [InlineData("namespace Shop.Other; class Other { int Run(Shop.Modules.Billing.Payments p) => p.A().Value; }", "global usings")]
    public void A_result_that_code_which_is_not_read_may_use_keeps_its_error(string text, string reason)
    {
        var log = new SourceFile("src/Log.cs", Log, Editable: false);
        var other = new SourceFile("src/Other.cs", text + " class More { object Run() => Success(1); }", Editable: true) { CertainUsings = ["Shop.Kernel", "static Shop.Logging.Log"] };
        var request = Request([Kernel, log, other, File("public Result<int, ApiError> A() => 1; public Result<string, ApiError> B() => \"\";")]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "static Shop.Logging.Log"] });

        Member(rewriting).ShouldBe("public Result<int, ApiError> A() => 1; public Result<string> B() => \"\";");
        rewriting.Left.ShouldContain(use => use.Reason.Contains(reason, StringComparison.Ordinal) && use.Reason.Contains("so `Result<int, ApiError>` stays", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false, "Result<int> A() { return 1; } Option<int> B() => Option<int>.None;")]
    [InlineData(false, true, "Result<int> A() { return Success(1); } int? B() => null;")]
    public void Only_the_api_the_project_moved_away_from_is_rewritten(bool results, bool absence, string expected)
    {
        var request = Request([Kernel, File("Result<int> A() { return Success(1); } Option<int> B() => Option<int>.None;")]) with { Results = results, Absence = absence };

        Member(OldApiRewriter.Rewrite(request)).ShouldBe(expected);
    }

    [Fact]
    public void Everything_around_a_rewrite_stays_as_it_was_line_endings_and_comments_included()
    {
        const string old = "// one\r\n    Result<int>   A( )\r\n    {\r\n        return Success(\r\n            1); // two\r\n    }";

        Member(Rewrite(old)).ShouldBe("// one\r\n    Result<int>   A( )\r\n    {\r\n        return 1; // two\r\n    }");
    }

    private static SourceFile Kernel => new(MovedKernel.Path, MovedKernel.Text, Editable: false);

    private static SourceFile File(string member) => new(Path, Header + member + "\n}\n", Editable: true);

    private static Rewriting Rewrite(string member) => OldApiRewriter.Rewrite(Request([Kernel, File(member)]));

    private static RewriteRequest Request(IReadOnlyList<SourceFile> files) =>
        new("Shop", ["Shop.Kernel", "static Shop.Kernel.ResultTransition"], files, Results: true, Absence: true);

    /// <summary>The member under test as the run leaves it; the header around it must stay as it was.</summary>
    private static string Member(Rewriting rewriting)
    {
        var text = rewriting.Changed.ShouldHaveSingleItem().Text;
        text.ShouldStartWith(Header);
        return text[Header.Length..^3];
    }

    private static int Lines(string text) => text.Count(character => character == '\n');
}
