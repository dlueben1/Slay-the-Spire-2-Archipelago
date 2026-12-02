namespace StS2AP.Domain;

/// <summary>A successful decode or decision.</summary>
public sealed record Ok<T>(T Value);

/// <summary>A rejected decode or decision.</summary>
public sealed record Error<TError>(TError Value);

/// <summary>
/// Outcome of validating untrusted save, lobby or wire data. Callers usually pattern match
/// (<c>result is Ok&lt;T&gt;(var value)</c>); the properties below suit simple checks.
/// </summary>
public union Result<T, TError>(Ok<T>, Error<TError>)
{
    public bool IsOk => this is Ok<T>;

    public bool IsError => this is Error<TError>;

    /// <summary>The successful value. Throws when the result is an error.</summary>
    public T ResultValue => this is Ok<T> ok
        ? ok.Value
        : throw new InvalidOperationException("The result is an error, not a value.");

    /// <summary>The error. Throws when the result is a value.</summary>
    public TError ErrorValue => this is Error<TError> error
        ? error.Value
        : throw new InvalidOperationException("The result is a value, not an error.");
}
