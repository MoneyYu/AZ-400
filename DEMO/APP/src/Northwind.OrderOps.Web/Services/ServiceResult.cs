using System.Diagnostics.CodeAnalysis;

namespace Northwind.OrderOps.Web.Services;

/// <summary>A value, or the validation errors that prevented it. Error keys are camelCase property paths such as <c>contact.email</c>.</summary>
public sealed class ServiceResult<T>
{
    private ServiceResult(T? value, IReadOnlyDictionary<string, string[]> errors)
    {
        Value = value;
        Errors = errors;
    }

    public T? Value { get; }

    public IReadOnlyDictionary<string, string[]> Errors { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    public bool Succeeded => Errors.Count == 0;

    public IEnumerable<string> Messages => Errors.Values.SelectMany(messages => messages);

    public static ServiceResult<T> Success(T value) => new(value, new Dictionary<string, string[]>());

    public static ServiceResult<T> Failure(IReadOnlyDictionary<string, string[]> errors) => new(default, errors);

    public static ServiceResult<T> Failure(string key, string message) =>
        new(default, new Dictionary<string, string[]> { [key] = [message] });
}

/// <summary>Collects validation messages by key.</summary>
internal sealed class ErrorBag
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool Any => _errors.Count > 0;

    public void Add(string key, string message)
    {
        if (!_errors.TryGetValue(key, out var messages))
        {
            _errors[key] = messages = [];
        }

        messages.Add(message);
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() =>
        _errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
}
