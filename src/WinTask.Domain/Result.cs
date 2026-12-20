using System;

namespace WinTask.Domain;

public sealed record WinTaskError(string Code, string Message, string? Stage = null);

/// <summary>Expected failures use Result; exceptions are reserved for bugs and unrecoverable faults.</summary>
public readonly struct Result<T>
{
    private readonly T? _value;

    private Result(T value, WinTaskError? error)
    {
        _value = value;
        Error = error;
    }

    public bool IsSuccess => Error is null;

    public WinTaskError? Error { get; }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"Result is a failure: {Error!.Code}");

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(WinTaskError error) =>
        new(default!, error ?? throw new ArgumentNullException(nameof(error)));

    public static Result<T> Failure(string code, string message, string? stage = null) =>
        new(default!, new WinTaskError(code, message, stage));
}
