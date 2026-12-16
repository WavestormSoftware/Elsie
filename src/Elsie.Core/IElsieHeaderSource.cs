namespace Elsie;

/// <summary>Fast first-value / values lookup for host-provided header collections.</summary>
internal interface IElsieHeaderSource
{
    bool TryGetFirst(string name, out string? value);

    IReadOnlyList<string> GetValues(string name);
}
