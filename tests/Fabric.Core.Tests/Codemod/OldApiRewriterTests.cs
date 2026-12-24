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

    private const string Shapes = "interface IShape; class Shape : IShape; sealed class Square : Shape; interface IProblem;";

    [Theory]
    // return Success(x), return Failure(e)
    [InlineData("Result<int> A() { return Success(1); }", "Result<int> A() { return 1; }")]
    [InlineData("Result<int> A() { return Failure(new NotFound()); }", "Result<int> A() { return new NotFound(); }")]
    [InlineData("Result<int> A() => Success(1 + 2);", "Result<int> A() => 1 + 2;")]
    [InlineData("async Task<Result<Unit>> A() { await Task.Yield(); return Success(Unit.Value); }", "async Task<Result<Unit>> A() { await Task.Yield(); return Unit.Value; }")]
    [InlineData("Result<int> A(bool b) { return b ? Success(1) : Failure(new NotFound()); }", "Result<int> A(bool b) { return b ? 1 : new NotFound(); }")]
    [InlineData("Result<int> A(bool b) => b switch { true => Success(1), _ => Failure(new NotFound()) };", "Result<int> A(bool b) => b switch { true => 1, _ => new NotFound() };")]
    [InlineData("Result<int> A(bool b) { Result<int> r = b ? Success(1) : Failure(new NotFound()); return r; }", "Result<int> A(bool b) { Result<int> r = b ? 1 : new NotFound(); return r; }")]
    [InlineData("Result<int> A(bool b) { Result<int> r; r = b switch { true => Success(1), _ => Failure(new NotFound()) }; return r; }", "Result<int> A(bool b) { Result<int> r; r = b switch { true => 1, _ => new NotFound() }; return r; }")]
    [InlineData("Task<Result<int>> A(bool b) => Task.FromResult<Result<int>>(b ? Success(1) : Failure(new NotFound()));", "Task<Result<int>> A(bool b) => Task.FromResult<Result<int>>(b ? 1 : new NotFound());")]
    [InlineData("Task<Result<int>> A() => Task.FromResult<Result<int>>(Success(1));", "Task<Result<int>> A() => Task.FromResult<Result<int>>(1);")]
    [InlineData("Result<int, DomainError> A() { return Failure<DomainError>(new Paid()); }", "Result<int, DomainError> A() { return new Paid(); }")]
    [InlineData("Result<int, ApiError> A() { return Result<int, ApiError>.Failure(new NotFound()); }", "Result<int, ApiError> A() { return new NotFound(); }")]
    [InlineData("async Task<Result<int, ApiError>> A() { await Task.Yield(); return Result<int, ApiError>.Success(1); }", "async Task<Result<int, ApiError>> A() { await Task.Yield(); return 1; }")]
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
    [InlineData("int A(Option<Holder> o) { if (!o.HasValue) return 0; o.Value.Counter.Next(); return o.Value.Counter.Next(); } struct Holder { public Counter Counter; } struct Counter { private int at; public int Next() => ++at; }", "int A(Holder? o) { if (!o.HasValue) return 0; o.Value.Counter.Next(); return o.Value.Counter.Next(); } struct Holder { public Counter Counter; } struct Counter { private int at; public int Next() => ++at; }")]
    [InlineData("int A(Option<Pair> o) { if (!o.HasValue) return 0; return o.Value.One; } struct Pair { public int One; }", "int A(Pair? o) { if (!o.HasValue) return 0; return o.Value.One; } struct Pair { public int One; }")]
    [InlineData("static Task<Option<Invoice>> Get(object by) => Task.FromResult(Option<Invoice>.None); async Task<bool> A() { var o = await Get(Package.Current); return o.HasValue; }", "static Task<Invoice?> Get(object by) => Task.FromResult((Invoice?)null); async Task<bool> A() { var o = await Get(Package.Current); return o.HasValue; }")]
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
    [InlineData("IReadOnlyList<Option<int>> A(List<Option<int>> o) => o;", "IReadOnlyList<int?> A(List<int?> o) => o;")]
    [InlineData("int A(List<Option<int>>? o) { if (o is null || o == null) return 0; foreach (var one in o) { if (one.HasValue) return o.Count; } return 0; }", "int A(List<int?>? o) { if (o is null || o == null) return 0; foreach (var one in o) { if (one.HasValue) return o.Count; } return 0; }")]
    [InlineData("int A((Option<int>, int) o) { var (one, two) = o; return one.HasValue ? two : 0; }", "int A((int?, int) o) { var (one, two) = o; return one.HasValue ? two : 0; }")]
    [InlineData("static List<Option<int>> Make() => []; Func<IEnumerable<Option<int>>> A() => Make;", "static List<int?> Make() => []; Func<IEnumerable<int?>> A() => Make;")]
    [InlineData("List<Option<int>> A(Items o) => o; sealed class Items : List<Option<int>>;", "List<int?> A(Items o) => o; sealed class Items : List<int?>;")]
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
    [InlineData("int A() { var r = Result<int, ApiError>.Success(1); return 1; }", "is not returned")]
    [InlineData("Result<int> A() { return Success(/* the total */ 1); }", "comment")]
    [InlineData("string A(bool b) { var n = b ? Success(1) : (byte)2; return n.GetType().Name; }", "has no type stated for it")]
    [InlineData("string A(bool b) { var n = b switch { true => (Success(1)), _ => (byte)2 }; return n.GetType().Name; }", "has no type stated for it")]
    [InlineData("object A(bool b) => b ? Success(1) : (byte)2;", "has no type stated for it")]
    [InlineData("object A(bool b) { object n = b ? (byte)2 : Success(1); return n; }", "has no type stated for it")]
    [InlineData("string A(bool b) => Name(b ? Success(1) : (byte)2); static string Name<T>(T n) => typeof(T).Name;", "has no type stated for it")]
    [InlineData("string A(bool b) { Func<object> n = () => b ? Success(1) : (byte)2; return n().GetType().Name; }", "has no type stated for it")]
    [InlineData("int A() { var r = Find(true); if (r.IsFailure) { Console.WriteLine(r.Error); return 0; } return 1; }", "r.IsFailure")]
    [InlineData("int A() { var r = Find(true); return r.IsFailure ? 0 : 1; }", "r.IsFailure")]
    [InlineData("int A() { if (Find(true).IsFailure) return 0; return 1; }", "Find(true).IsFailure")]
    [InlineData("int A(Result<object, ApiError> r) { if (r.IsFailure) return 0; return 1; }", "could be either case")]
    [InlineData("int A<TValue>(Result<TValue> r) where TValue : notnull { if (r.IsFailure) return 0; return 1; }", "could be either case")]
    [InlineData("int A() { var r = Pay(true); return r.Value; }", "r.Value")]
    // Absence
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (o.HasValue) return o.Value.Total; return 0; }", "o.HasValue")]
    [InlineData("async Task<int> A() => (await invoices.FindAsync(1)).Match(some => some.Total, () => 0);", "(await invoices.FindAsync(1)).Match")]
    [InlineData("async Task<int> A() => (await invoices.FindAsync(1)).Map(some => some.Total).GetOrDefault(0);", "`(await invoices.FindAsync(1)).Map` is the old API")]
    [InlineData("async Task<int> A() => (await invoices.FindAsync(1)).GetOrDefault(new Invoice(\"\", 0)).Total;", "(await invoices.FindAsync(1)).GetOrDefault")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) return 0; o = null; return o.Value.Total; }", "assigned again")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) o = new Invoice(\"\", 1); return o.Value.Total; }", "does not leave")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o/* why */.HasValue) return 0; return o.Value.Total; }", "comment")]
    [InlineData("async Task<int> A() { var o = await invoices.FindAsync(1); if (!o.HasValue) return 0; return o/* why */.Value.Total; }", "comment")]
    [InlineData("Option<int> A() => Option<int>/* reason */.None;", "comment")]
    [InlineData("bool A(Found? o) { if (!o.HasValue) return false; return true; } sealed class Found : PackageOptional;", "derives from a type of a package")]
    // what would mean something else rewritten, or may
    [InlineData("string A(Option<int> o) => Pick(o); string Pick<T>(T x) => \"generic\"; string Pick(int? x) => \"nullable\";", "generic code given the option")]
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
    // shapes that are not certain, whatever they hold
    [InlineData("Option<List<Option<int>>> A() => Option<List<Option<int>>>.Some(new List<Option<int>>());", "holds an option in an option")]
    [InlineData("Option<Invoice> A(Option<int> o) => Option<Invoice>.Some(Pick(Option<int>.Some(1))); static Invoice Pick(Option<int> o) => new(\"1\", 1);", "makes one option inside another")]
    [InlineData("Option<string> A() => Option<string>.Some(null!);", "may be given a null")]
    [InlineData("Option<string> A(string? x) => Option<string>.Some(x!);", "may be given a null")]
    [InlineData("Option<Invoice> A() => Option<Invoice>.Some(default!);", "may be given a null")]
    [InlineData("Type A() => typeof(Option<int>[]);", "typeof(Option<int>[])")]
    [InlineData("Type A() => typeof(Dictionary<string, List<Option<int>>>);", "typeof(")]
    [InlineData("string A(Option<Invoice> o) => Describe(o); static string Describe<T>(T value) => typeof(T).Name;", "generic code")]
    [InlineData("string A(List<Option<int>> o) => Describe(o); static string Describe<T>(T value) => typeof(T).Name;", "generic code")]
    [InlineData("string A() => Describe<Option<int>>(); static string Describe<T>() => typeof(T).Name;", "generic code")]
    [InlineData("object A() => new Registry<Option<int>>(); sealed class Registry<T> { public string Name => typeof(T).Name; }", "generic code")]
    [InlineData("string A(Registry<Option<int>> r) => r.Name; sealed class Registry<T> { public string Name => typeof(T).Name; }", "generic code")]
    // an option in another type, where a conversion gives it one that does not name the option
    [InlineData("object A(List<Option<int>> o) => o;", "`Option<int>` stays")]
    [InlineData("dynamic A(List<Option<int>> o) => o;", "`Option<int>` stays")]
    [InlineData("bool A() { System.Collections.IList xs = new List<Option<int>> { Option<int>.None }; return xs[0] is null; }", "`Option<int>` stays")]
    [InlineData("void A(List<Option<int>> o) => Take(o); static void Take(object any) { }", "`Option<int>` stays")]
    [InlineData("void A(List<Option<int>> o) => Take(1, o); static void Take(params object[] any) { }", "`Option<int>` stays")]
    [InlineData("object A(List<Option<int>> o) => (System.Collections.IEnumerable)o;", "`Option<int>` stays")]
    [InlineData("int A(List<Option<int>> o) => (o as System.Collections.ICollection)!.Count;", "`Option<int>` stays")]
    [InlineData("int A(List<Option<int>> o) => o is System.Collections.ICollection all ? all.Count : 0;", "`Option<int>` stays")]
    [InlineData("int A(List<Option<int>> o) => o switch { System.Collections.ICollection all => all.Count, _ => 0 };", "`Option<int>` stays")]
    [InlineData("IEnumerable<object> A(IEnumerable<List<Option<int>>> o) => o;", "`Option<int>` stays")]
    [InlineData("object[] A(List<Option<int>> o) => [o];", "`Option<int>` stays")]
    [InlineData("void A(List<List<Option<int>>> o) { foreach (object one in o) { Console.WriteLine(one); } }", "`Option<int>` stays")]
    [InlineData("object[] A(List<List<Option<int>>> o) => [.. o];", "`Option<int>` stays")]
    [InlineData("Func<object> A(List<Option<int>> o) => () => o;", "`Option<int>` stays")]
    [InlineData("static List<Option<int>> Make() => []; Func<object> A() => Make;", "`Option<int>` stays")]
    [InlineData("static void Take(object any) { } Action<List<Option<int>>> A() => Take;", "`Option<int>` stays")]
    [InlineData("object? A((List<Option<int>>, int) o) { object? one; (one, _) = o; return one; }", "`Option<int>` stays")]
    [InlineData("Task A(Task<Option<int>> o) => o;", "`Option<int>` stays")]
    [InlineData("(object, List<Option<int>>) A((List<Option<int>>, List<Option<int>>) o) => o;", "`Option<int>` stays")]
    [InlineData("string A(List<Option<int>> o) => $\"{o}\";", "`Option<int>` stays")]
    [InlineData("string A(List<Option<int>> o) => \"\" + o;", "`Option<int>` stays")]
    [InlineData("Type A(List<Option<int>> o) => o.GetType();", "`Option<int>` stays")]
    [InlineData("string? A((Option<int>, int) o) => o.ToString();", "`Option<int>` stays")]
    [InlineData("int A(List<Option<int>> o) => o.Count(); } static class Any { public static int Count(this System.Collections.IEnumerable all) => 1;", "`Option<int>` stays")]
    [InlineData("object A(Option<int> o) => new { o };", "`Option<int>` stays")]
    [InlineData("bool A() { System.Collections.IList xs = new Items { Option<int>.None }; return xs[0] is null; } sealed class Items : List<Option<int>>;", "`Option<int>` stays")]
    [InlineData("object A(List<Items> o) => o; sealed class Items : List<Option<int>>;", "`Option<int>` stays")]
    [InlineData("object A<T>(T o) where T : Items => o; class Items : List<Option<int>>;", "`Option<int>` stays")]
    [InlineData("object? A(Items o) => First(o); static object? First<T>(T o) where T : System.Collections.IList => o[0]; sealed class Items : List<Option<int>>;", "`Option<int>` stays")]
    [InlineData("bool A(Holder h) => h is { Values: System.Collections.IList xs } && xs[0] is null; sealed class Holder { public List<Option<int>> Values { get; } = [Option<int>.None]; }", "`Option<int>` stays")]
    [InlineData("bool A(Outer o) => o is { Inner.Values: System.Collections.IList { Count: 1 } }; sealed record Outer(Holder Inner); sealed class Holder { public List<Option<int>> Values { get; } = [Option<int>.None]; }", "`Option<int>` stays")]
    [InlineData("int A(object any) => any switch { Holder { Values: not System.Collections.IList } => 1, _ => 0 }; sealed class Holder { public List<Option<int>> Values { get; } = [Option<int>.None]; }", "`Option<int>` stays")]
    [InlineData("bool A((int, List<Option<int>>) pair) => pair is (_, System.Collections.IList xs) && xs[0] is null;", "`Option<int>` stays")]
    [InlineData("bool A(List<Option<int>>[] all) => all is [System.Collections.IList xs] && xs[0] is null;", "`Option<int>` stays")]
    [InlineData("object A(Node o) => o; sealed class Node : List<Option<int>>, IEquatable<Node> { public bool Equals(Node? other) => false; }", "`Option<int>` stays")]
    [InlineData("Option<int> A() => Option<int>.Some(default);", "`Option<int>` stays")]
    [InlineData("Option<int> A() => Option<int>.Some((default));", "`Option<int>` stays")]
    [InlineData("Option<int> A(bool b) => Option<int>.Some(b switch { true => default, false => default });", "`Option<int>` stays")]
    [InlineData("Result<int> A() { return Success<int>(default); }", "has no type of its own")]
    [InlineData("Result<int, ApiError> A() { return Result<int, ApiError>.Success(default); }", "Result<int, ApiError>.Success(default)")]
    // what a call gives that this command cannot read whole
    [InlineData("static Task<Option<int>> Get(object by) => Task.FromResult(Option<int>.None); async Task<int> A() { var o = await Get(Package.Current); return o.Match(some => some, () => 0); }", "a call this command cannot read whole")]
    [InlineData("static Task<Option<Name>> Get(object by) => Task.FromResult(Option<Name>.None); async Task<string> A() { var o = await Get(Package.Current); return o.Value.Value; } sealed record Name(string Value);", "a call this command cannot read whole")]
    [InlineData("static Task<Result<int, ApiError>> Get(object by) => Task.FromResult<Result<int, ApiError>>(1); async Task<int> A() { var r = await Get(Package.Current); return r.Value; }", "`r.Value` is the old API")]
    // what the build refuses
    [InlineData("private Option<int> last = Option<int>.None; public bool Has() => last.HasValue;", "CS0649")]
    [InlineData("void A() { Option<int> last = Option<int>.None; }", "CS0219")]
    // the rest of the old API, however it is reached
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
    public void Names_a_place_that_keeps_an_option_for_two_reasons_once()
    {
        var rewriting = Rewrite("string? A(Option<int> o) => o.ToString();");

        rewriting.Left.Where(use => use.Reason.Contains("`Option<int>` stays", StringComparison.Ordinal)).ShouldHaveSingleItem();
    }

    [Theory]
    // Shouldly, on a result of the Domain's or one that names its error: its Value is the success's until 0.14.0
    [InlineData("shouldly", "void A(Result<Invoice, ApiError> r) { r.IsSuccess.ShouldBeTrue(); }", "void A(Result<Invoice, ApiError> r) { (r is Invoice).ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A(Result<Invoice, ApiError> r) { r.IsFailure.ShouldBeFalse(\"why\"); }", "void A(Result<Invoice, ApiError> r) { (r is Invoice).ShouldBeTrue(\"why\"); }")]
    [InlineData("shouldly", "void A() { Pay(true).IsFailure.ShouldBeTrue(); }", "void A() { (Pay(true) is DomainError).ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A(Result<Invoice, ApiError> r, int n) { r.IsSuccess.ShouldBeFalse(customMessage: $\"step {n}\"); }", "void A(Result<Invoice, ApiError> r, int n) { (r is ApiError).ShouldBeTrue(customMessage: $\"step {n}\"); }")]
    [InlineData("shouldly", "static Task<Result<Guid, ApiError>> Get(object by) => Task.FromResult<Result<Guid, ApiError>>(Guid.Empty); async Task A() { var r = await Get(Package.Current); r.IsSuccess.ShouldBeTrue(); (await Get(Package.Current)).IsSuccess.ShouldBeTrue(); }", "static Task<Result<Guid, ApiError>> Get(object by) => Task.FromResult<Result<Guid, ApiError>>(Guid.Empty); async Task A() { var r = await Get(Package.Current); (r is Guid).ShouldBeTrue(); ((await Get(Package.Current)) is Guid).ShouldBeTrue(); }")]
    // on a result of one type, whose Value is what it holds
    [InlineData("shouldly", "void A() { Find(true).IsSuccess.ShouldBeTrue(); }", "void A() { Find(true).Value.ShouldBeOfType<Invoice>(); }")]
    [InlineData("shouldly", "void A(Result<List<int>> r) { r.IsSuccess.ShouldBeTrue(\"why\"); }", "void A(Result<List<int>> r) { r.Value.ShouldBeAssignableTo<List<int>>(\"why\"); }")]
    [InlineData("shouldly", "void A(Result<IReadOnlyList<int>> r) { r.IsFailure.ShouldBeTrue(\"why\"); }", "void A(Result<IReadOnlyList<int>> r) { r.Value.ShouldBeAssignableTo<ApiError>(\"why\"); }")]
    [InlineData("shouldly", "void A(Result<int> r) { r.IsSuccess.ShouldBeFalse(\"why\"); }", "void A(Result<int> r) { r.Value.ShouldBeAssignableTo<ApiError>(\"why\"); }")]
    // AwesomeAssertions
    [InlineData("awesome-assertions", "void A(Result<Invoice, ApiError> r) { r.IsFailure.Should().BeTrue(because: \"why\"); }", "void A(Result<Invoice, ApiError> r) { (r is ApiError).Should().BeTrue(because: \"why\"); }")]
    [InlineData("awesome-assertions", "void A(Result<int> r) { r.IsSuccess.Should().BeTrue(); }", "void A(Result<int> r) { r.Value.Should().BeOfType<int>(); }")]
    [InlineData("awesome-assertions", "void A(Result<int> r) { r.IsSuccess.Should().BeFalse(\"why\"); }", "void A(Result<int> r) { r.Value.Should().BeAssignableTo<ApiError>(\"why\"); }")]
    public void An_assertion_on_whether_a_result_succeeded_asserts_on_the_case_it_holds(string assertions, string old, string expected)
    {
        var rewriting = OldApiRewriter.Rewrite(Asserting(assertions, old));

        Member(rewriting).ShouldBe(expected);
        rewriting.Left.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("shouldly", "void A(Result<object, ApiError> r) { r.IsSuccess.ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A<T>(Result<T, ApiError> r) where T : notnull { r.IsSuccess.ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A(Result<PackageRow, ApiError> r) { r.IsSuccess.ShouldBeTrue(); }")]
    [InlineData("shouldly", "Action A(Result<int> r) => () => r.IsSuccess.ShouldBeTrue();")]
    [InlineData("shouldly", "void A(Result<int>? r) { r?.IsSuccess.ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A(Result<int> r) { r.IsSuccess.ShouldBeTrue(); } } static class Own { public static void ShouldBeTrue(this bool x) { }")]
    [InlineData("shouldly", "void A(Result<int> r) { r.IsSuccess/* why */.ShouldBeTrue(); }")]
    [InlineData("shouldly", "void A(Result<int> r) { r.IsSuccess.ShouldBe(true); }")]
    [InlineData("shouldly", "void A(Result<int> r) { r.IsSuccess.Should().BeTrue(); }")]
    [InlineData("awesome-assertions", "void A(Result<int> r) { r.IsSuccess.Should().BeTrue().And.Subject.ToString(); }")]
    public void An_assertion_it_does_not_know_stays_and_is_named(string assertions, string old)
    {
        var rewriting = OldApiRewriter.Rewrite(Asserting(assertions, old));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("IsSuccess", StringComparison.Ordinal), string.Join('\n', rewriting.Left));
    }

    [Fact]
    public void A_file_this_command_fails_on_is_left_and_named_and_the_others_are_rewritten()
    {
        var other = new SourceFile("src/Other.cs", "namespace Shop.Other; class Other { Result<int> A() { return Success(1); } Option<int> B() => Option<int>.None; }", Editable: true);
        var request = Request([Kernel, other, File("Result<int> A() { return Success(1); } Option<int> B() => Option<int>.None; Option<string> C() => Option<string>.None;")]);

        var rewriting = OldApiRewriter.Rewrite(request, path => _ = path == other.Path ? throw new InvalidOperationException("no such node") : path);

        Member(rewriting).ShouldBe("Result<int> A() { return 1; } Option<int> B() => Option<int>.None; string? C() => null;");
        rewriting.Left.ShouldContain(use => use.Path == other.Path && use.Reason.Contains("failed on this file", StringComparison.Ordinal) && use.Reason.Contains("no such node", StringComparison.Ordinal));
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
    [InlineData("public Option<Invoice> this[int i] => Option<Invoice>.None;", "int A() => new Payments(null!)[0].Match(some => some.Total, () => 0);")]
    [InlineData("public static implicit operator Option<Invoice>(Payments all) => Option<Invoice>.None;", "int A(object o) => Pick(new Payments(null!));")]
    [InlineData("public static Option<Invoice> operator !(Payments all) => Option<Invoice>.None;", "int A() => (!new Payments(null!)).Match(some => some.Total, () => 0);")]
    [InlineData("public delegate Option<Invoice> Finder(); public Finder Found = null!;", "int A() => new Payments(null!).Found().Match(some => some.Total, () => 0);")]
    [InlineData("public sealed class All : List<Option<Invoice>>; public All Found = null!;", "int A() => new Payments(null!).Found[0].Match(some => some.Total, () => 0);")]
    [InlineData("public IEnumerator<Option<Invoice>> GetEnumerator() => null!;", "void A() { foreach (var one in new Payments(null!)) one.Match(some => some.Total, () => 0); }")]
    [InlineData("public void Deconstruct(out Option<Invoice> one, out int two) { one = Option<Invoice>.None; two = 1; }", "void A() { var (found, _) = new Payments(null!); found.Match(some => some.Total, () => 0); }")]
    [InlineData("public sealed record Pair(Option<Invoice> One, int Two); public Pair Found = null!;", "void A() { var (some, _) = new Payments(null!).Found; some.Match(one => one.Total, () => 0); }")]
    public void Options_stay_that_switched_off_code_of_another_file_reaches_without_a_name(string declared, string inactive)
    {
        var other = new SourceFile("src/Third.cs", $"namespace Shop.Modules.Billing;\n#if DEBUG\nclass Third {{ {inactive} }}\n#endif\n", Editable: true);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, other, File(declared)]));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == other.Path && use.Reason.Contains("Option<Invoice>", StringComparison.Ordinal));
    }

    [Fact]
    public void An_error_type_a_using_of_another_project_imports_is_named_in_full()
    {
        var error = new SourceFile("src/Errors.cs", "namespace Shop.Errors; public sealed record CustomError(string Code);", Editable: true);
        var used = File("int A(Result<int, Shop.Errors.CustomError> r) { if (r.IsFailure) return 0; return 1; }") with { CertainUsings = ["System", "System.Collections.Generic", "System.Threading.Tasks", "Shop.Kernel", "static Shop.Kernel.ResultTransition"] };
        var request = Request([Kernel, error, used]);

        var rewriting = OldApiRewriter.Rewrite(request with { GlobalUsings = [.. request.GlobalUsings, "Shop.Errors"] });

        Member(rewriting).ShouldBe("int A(Result<int, Shop.Errors.CustomError> r) { if (r is Shop.Errors.CustomError) return 0; return 1; }");
    }

    [Fact]
    public void A_using_of_another_namespace_block_does_not_shorten_a_name()
    {
        var errors = new SourceFile("src/Errors.cs", "namespace Shop.Errors; public sealed class Gone { }", Editable: true);
        const string old = "namespace Shop.One { using Shop.Errors; class A { } } namespace Shop.Two { class B { int Run(Result<int, Shop.Errors.Gone> r) { if (r.IsFailure) return 0; return 1; } } }";
        var used = new SourceFile("src/Two.cs", old, Editable: true) { CertainUsings = ["Shop.Kernel"] };

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, errors, used]) with { GlobalUsings = ["Shop.Kernel", "Shop.Errors"] });

        rewriting.Changed.ShouldHaveSingleItem().Text.ShouldBe(old.Replace("r.IsFailure", "r is Shop.Errors.Gone", StringComparison.Ordinal));
    }

    [Fact]
    public void A_using_of_the_enclosing_namespace_block_shortens_a_name()
    {
        var errors = new SourceFile("src/Errors.cs", "namespace Shop.Errors; public sealed class Gone { }", Editable: true);
        const string old = "namespace Shop.Two { using Shop.Errors; class B { int Run(Result<int, Gone> r) { if (r.IsFailure) return 0; return 1; } } }";
        var used = new SourceFile("src/Two.cs", old, Editable: true) { CertainUsings = ["Shop.Kernel"] };

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, errors, used]) with { GlobalUsings = ["Shop.Kernel"] });

        rewriting.Changed.ShouldHaveSingleItem().Text.ShouldBe(old.Replace("r.IsFailure", "r is Gone", StringComparison.Ordinal));
    }

    [Fact]
    public void A_type_of_the_Kernel_is_named_in_full_where_the_file_does_not_import_it()
    {
        const string old = "namespace Shop.Two { class B { int Run(Shop.Kernel.Result<int, Shop.Kernel.DomainError> r) { if (r.IsFailure) return 0; return 1; } } }";
        var used = new SourceFile("src/Two.cs", old, Editable: true) { CertainUsings = [] };
        var kernel = Kernel with { Text = Kernel.Text.Replace("public T Value =>", "public bool IsFailure => held is TError; public T Value =>", StringComparison.Ordinal) };

        var rewriting = OldApiRewriter.Rewrite(Request([kernel, used]));

        rewriting.Changed.ShouldHaveSingleItem().Text.ShouldBe(old.Replace("r.IsFailure", "r is Shop.Kernel.DomainError", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("class Node<T> : List<Node<T[]>>;", "int? A(Node<int> n, int? o) => o;", null)]
    [InlineData("class Node<T> : List<Option<Node<T[]>>>;", null, "never end")]
    public async Task A_type_whose_bases_never_end_does_not_end_the_run(string node, string? expected, string? reason)
    {
        var file = File("Option<int> A(Node<int> n, Option<int> o) => o; " + node);

        var run = Task.Run(() => OldApiRewriter.Rewrite(Request([Kernel, file])), TestContext.Current.CancellationToken);
        var rewriting = await run.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        if (expected is not null)
        {
            Member(rewriting).ShouldBe($"{expected} {node}");
        }
        else
        {
            rewriting.Changed.ShouldBeEmpty();
            rewriting.Left.ShouldContain(use => use.Path == Path && use.Reason.Contains(reason!, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("IShape", "DomainError")]
    [InlineData("IReadOnlyList<int>", "DomainError")]
    [InlineData("Shape", "IProblem")]
    [InlineData("IShape", "IProblem")]
    [InlineData("IShape[]", "IProblem[]")]
    public void A_guard_stays_where_a_value_may_be_an_error_too(string value, string error)
    {
        var rewriting = Rewrite($"int A(Result<{value}, {error}> r) {{ if (r.IsFailure) return 0; return 1; }} {Shapes}");

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldHaveSingleItem().Reason.ShouldContain("could be either case");
    }

    [Theory]
    [InlineData("Shape", "DomainError")]
    [InlineData("Square", "IProblem")]
    [InlineData("int", "IProblem")]
    [InlineData("string[]", "DomainError")]
    public void A_guard_is_rewritten_where_no_value_can_be_an_error(string value, string error) =>
        Member(Rewrite($"int A(Result<{value}, {error}> r) {{ if (r.IsFailure) return 0; return 1; }} {Shapes}"))
            .ShouldBe($"int A(Result<{value}, {error}> r) {{ if (r is {error}) return 0; return 1; }} {Shapes}");

    [Fact]
    public void A_guard_on_a_union_asks_what_IsFailure_asked_whatever_the_value_may_be() =>
        Member(Rewrite($"int A(Result<IShape> r) {{ if (r.IsFailure) return 0; return 1; }} {Shapes}"))
            .ShouldBe($"int A(Result<IShape> r) {{ if (r is ApiError) return 0; return 1; }} {Shapes}");

    [Theory]
    [InlineData("Result<IShape>")]
    [InlineData("Result<IShape, DomainError>")]
    public void An_assertion_that_a_result_succeeded_stays_where_its_value_may_be_an_error_too(string result)
    {
        var rewriting = OldApiRewriter.Rewrite(Asserting("shouldly", $"void A({result} r) {{ r.IsSuccess.ShouldBeTrue(); }} {Shapes}"));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldHaveSingleItem().Reason.ShouldContain("r.IsSuccess");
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

    [Theory]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "object? A() => Payments.Read();")]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "bool A() { var found = Payments.Read(); return found.HasValue; }")]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "Func<object> A() => () => Payments.Read();")]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "Delegate A() => Payments.Read;")]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "void A() => Missing.Send(Payments.Read());")]
    [InlineData("public static Option<Invoice> Read(object by) => Option<Invoice>.None;", "object? A() => Payments.Read(Missing.Current);")]
    [InlineData("public static List<Option<Invoice>> All = [];", "object A() => Payments.All;")]
    [InlineData("public static List<Option<Invoice>> All = [];", "void A() { foreach (object one in Payments.All) { Console.WriteLine(one); } }")]
    [InlineData("public sealed class Items : List<Option<Invoice>>; public static Items All = [];", "System.Collections.IList A() => Payments.All;")]
    [InlineData("public Option<Invoice> this[int i] => Option<Invoice>.None;", "object? A(Payments p) => p[0];")]
    [InlineData("public static implicit operator Option<Invoice>(Payments all) => Option<Invoice>.None; public static int Take(Option<Invoice> one) => 1;", "int A(Payments p) => Payments.Take(p);")]
    [InlineData("public void Deconstruct(out Option<Invoice> one, out int two) { one = Option<Invoice>.None; two = 1; }", "object? A(Payments p) { object? one; (one, _) = p; return one; }")]
    [InlineData("public static Option<T> Find<T>(T one) where T : class => Option<T>.None;", "object? A() => Payments.Find(\"x\");")]
    [InlineData("public static Option<Invoice> Read() => Option<Invoice>.None;", "object? A() => Missing.Of(new Payments(null!)).Read();")]
    [InlineData("public Option<Invoice> this[int i] => Option<Invoice>.None;", "object? A() => Missing.Of(new Payments(null!))[0];")]
    public void An_option_that_flows_into_a_file_that_is_not_editable_stays(string declared, string used)
    {
        var generated = new SourceFile("src/Generated.cs", $"using System; namespace Shop.Modules.Billing; class Generated {{ {used} }}", Editable: false);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, generated, File(declared)]));

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Path == generated.Path && use.Reason.Contains("in a file this command does not change", StringComparison.Ordinal));
    }

    [Fact]
    public void An_option_that_a_file_that_is_not_editable_does_not_use_does_not_stay()
    {
        var generated = new SourceFile("src/Generated.cs", "namespace Shop.Modules.Billing; class Generated { int A() => Payments.Total(); object B() => Missing.Build(columns => columns.Total); }", Editable: false);

        var rewriting = OldApiRewriter.Rewrite(Request([Kernel, generated, File("public static int Total() => 1; public Option<int> this[int i] => Option<int>.None; public Option<Invoice> Read() => Option<Invoice>.None;")]));

        Member(rewriting).ShouldBe("public static int Total() => 1; public int? this[int i] => null; public Invoice? Read() => null;");
        rewriting.Left.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("return Success(1);", "Success")]
    [InlineData("return Result<int, ApiError>.Failure(new NotFound());", "Failure")]
    [InlineData("if (r.IsFailure) return 0;", "IsFailure")]
    [InlineData("Console.WriteLine(r?.Error);", "Error")]
    [InlineData("return r.Match(x => x, _ => 0);", "Match")]
    [InlineData("return r.MapError(x => x);", "MapError")]
    [InlineData("return r is SuccessOutcome<int>;", "SuccessOutcome")]
    [InlineData("return r is { IsSuccess: true };", "IsSuccess")]
    [InlineData("Console.WriteLine($\"{r.IsSuccess}\");", "IsSuccess")]
    [InlineData("#if TRACE\nif (r.IsFailure) return 0;\n#endif", "IsFailure")]
    public void An_old_result_call_that_a_compilation_symbol_switches_off_is_named(string inactive, string name)
    {
        var rewriting = Rewrite($"void A()\n{{\n#if DEBUG\n{inactive}\n#endif\n}}");

        rewriting.Changed.ShouldBeEmpty();
        var line = Header.Count(letter => letter == '\n') + (inactive.StartsWith('#') ? 5 : 4);
        rewriting.Left.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            use => use.Line.ShouldBe(line),
            use => use.Reason.ShouldContain($"`{name}`"),
            use => use.Reason.ShouldContain("switches off"));
    }

    [Fact]
    public void Switched_off_code_without_the_old_api_is_not_named()
    {
        Rewrite("void A()\n{\n#if DEBUG\nConsole.WriteLine(\"r.IsFailure\"); // Success(1)\nError(2);\n#endif\n}").Left.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Console.WriteLine(\"open);")]
    [InlineData("/* open")]
    [InlineData("Console.WriteLine(\"\"\"open);")]
    [InlineData("Console.WriteLine($\"{open);")]
    public void A_file_whose_switched_off_code_cannot_be_read_stays_as_a_file_that_is_not_read(string inactive)
    {
        var rewriting = Rewrite($"Result<int> A() {{ return Success(1); }} Option<int> B() => Option<int>.None;\n#if DEBUG\n{inactive}\n#endif\n");

        rewriting.Changed.ShouldBeEmpty();
        rewriting.Left.ShouldContain(use => use.Reason.Contains("cannot be read", StringComparison.Ordinal));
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

    private static RewriteRequest Asserting(string assertions, string member)
    {
        var request = Request([Kernel, File(member)]);
        return request with { Assertions = assertions, GlobalUsings = [.. request.GlobalUsings, assertions == "shouldly" ? "Shouldly" : "AwesomeAssertions"] };
    }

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
