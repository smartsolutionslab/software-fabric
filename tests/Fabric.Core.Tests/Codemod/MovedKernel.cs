namespace Fabric.Core.Tests.Codemod;

/// <summary>
/// The Kernel of a project just moved to <c>union</c> and <c>nullable</c>, cut to what the codemod reads: the new types,
/// and the old API that stays for one release (ADR-0016 C5).
/// </summary>
internal static class MovedKernel
{
    public const string Path = "src/Kernel/Kernel.cs";

    public const string Text = """
        using System.Net;
        using System.Runtime.CompilerServices;

        namespace Shop.Kernel;

        public abstract record DomainError(string Code, string Message);

        public abstract record ApiError(string Code, string Message, HttpStatusCode Status)
        {
            public static ApiError From(DomainError error, HttpStatusCode status) => new Mapped(error.Code, error.Message, status);

            private sealed record Mapped(string Code, string Message, HttpStatusCode Status) : ApiError(Code, Message, Status);
        }

        public readonly record struct Unit { public static Unit Value => default; }

        public union Result<T>(T, ApiError) where T : notnull;

        [Union]
        public readonly struct Result<T, TError> : Result<T, TError>.IUnionMembers where T : notnull where TError : notnull
        {
            private readonly object held;
            private Result(object held) { this.held = held; }
            public interface IUnionMembers
            {
                object? Value { get; }
                static abstract Result<T, TError> Create(T value);
                static abstract Result<T, TError> Create(TError error);
            }
            public T Value => held is T value ? value : throw new System.InvalidOperationException();
            object? IUnionMembers.Value => held;
            static Result<T, TError> IUnionMembers.Create(T value) => new(value);
            static Result<T, TError> IUnionMembers.Create(TError error) => new(error);
            public static Result<T, TError> Success(T value) => new(value);
            public static Result<T, TError> Failure(TError error) => new(error);
        }

        public static class ResultTransition
        {
            public static T Success<T>(T value) where T : notnull => value;
            public static TError Failure<TError>(TError error) where TError : notnull => error;
            extension<T>(Result<T> result) where T : notnull
            {
                public bool IsSuccess => result is not ApiError;
                public bool IsFailure => result is ApiError;
                public ApiError Error => result is ApiError error ? error : throw new System.InvalidOperationException();
            }
            extension<T, TError>(Result<T, TError> result) where T : notnull where TError : notnull
            {
                public bool IsSuccess => result is not TError;
                public bool IsFailure => result is TError;
                public TError Error => result is TError error ? error : throw new System.InvalidOperationException();
            }
        }

        public readonly struct Option<T> where T : notnull
        {
            private readonly T value;
            private Option(T value) { this.value = value; HasValue = true; }
            public bool HasValue { get; }
            public T Value => HasValue ? value : throw new System.InvalidOperationException();
            public static Option<T> None => default;
            public static Option<T> Some(T value) => new(value);
            public TOut Match<TOut>(System.Func<T, TOut> some, System.Func<TOut> none) => HasValue ? some(value) : none();
            public Option<TOut> Map<TOut>(System.Func<T, TOut> mapper) where TOut : notnull => HasValue ? Option<TOut>.Some(mapper(value)) : default;
            public T GetOrDefault(T fallback) => HasValue ? value : fallback;
            public static bool operator ==(Option<T> left, Option<T> right) => Equals(left, right);
            public static bool operator !=(Option<T> left, Option<T> right) => !Equals(left, right);
            public override bool Equals(object? obj) => obj is Option<T> other && System.Collections.Generic.EqualityComparer<T>.Default.Equals(value, other.value);
            public override int GetHashCode() => 0;
        }

        public static class AbsenceTransition
        {
            extension<T>(T? value) where T : class
            {
                public bool HasValue => value is not null;
                public T Value => value ?? throw new System.InvalidOperationException();
                public TOut Match<TOut>(System.Func<T, TOut> some, System.Func<TOut> none) => value is null ? none() : some(value);
                public Option<TOut> Map<TOut>(System.Func<T, TOut> mapper) where TOut : notnull => value is null ? default : Option<TOut>.Some(mapper(value));
                public T GetOrDefault(T fallback) => value ?? fallback;
            }
        }
        """;
}
