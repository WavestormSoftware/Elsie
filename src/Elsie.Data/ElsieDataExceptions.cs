using System.Data.Common;
using System.Globalization;

namespace Elsie.Data;

/// <summary>Base exception for Elsie.Data errors.</summary>
public class ElsieDataException : Exception
{
    /// <summary>Initializes a new instance of the ElsieDataException class.</summary>
    public ElsieDataException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the ElsieDataException class.</summary>
    public ElsieDataException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Thrown when a result column cannot be mapped to the requested type.</summary>
public sealed class ElsieDataMappingException : ElsieDataException
{
    /// <summary>Initializes a new instance of the ElsieDataMappingException class.</summary>
    public ElsieDataMappingException(string columnName, Type targetType, string message)
        : base(message)
    {
        ColumnName = columnName;
        TargetType = targetType;
    }

    /// <summary>Initializes a new instance of the ElsieDataMappingException class.</summary>
    public ElsieDataMappingException(string columnName, Type targetType, string message, Exception innerException)
        : base(message, innerException)
    {
        ColumnName = columnName;
        TargetType = targetType;
    }

    /// <summary>The result column that failed to map.</summary>
    public string ColumnName { get; }

    /// <summary>The requested target type.</summary>
    public Type TargetType { get; }
}

/// <summary>Thrown when <c>QuerySingleAsync</c> or <c>QuerySingleOrDefaultAsync</c> finds more than one row.</summary>
public sealed class ElsieDataMultipleRowsException : ElsieDataException
{
    /// <summary>Initializes a new instance of the ElsieDataMultipleRowsException class.</summary>
    public ElsieDataMultipleRowsException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a database command fails or exceeds its statement timeout. Contains the command
/// text and parameter values (values are hidden when <see cref="ElsieDataOptions.HideParameterValues"/> is true).
/// </summary>
public sealed class ElsieDbCommandException : ElsieDataException
{
    internal ElsieDbCommandException(
        string commandText,
        IReadOnlyDictionary<string, object?> parameters,
        TimeSpan? commandTimeout,
        bool isTimeout,
        string message,
        Exception? innerException)
        : base(message, innerException!)
    {
        CommandText = commandText;
        Parameters = parameters;
        CommandTimeout = commandTimeout;
        IsTimeout = isTimeout;
    }

    /// <summary>The SQL command text.</summary>
    public string CommandText { get; }

    /// <summary>
    /// Bound parameters, keyed by name without a leading marker. Values are <c>***</c> when
    /// <see cref="ElsieDataOptions.HideParameterValues"/> is true.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; }

    /// <summary>Effective statement timeout, or null when the command used no timeout.</summary>
    public TimeSpan? CommandTimeout { get; }

    /// <summary>True when the command failed because its timeout elapsed.</summary>
    public bool IsTimeout { get; }

    /// <summary>The provider exception, when the failure came from the provider.</summary>
    public DbException? ProviderException => InnerException as DbException;

    internal static ElsieDbCommandException Create(
        string commandText,
        IReadOnlyList<KeyValuePair<string, object?>> parameters,
        TimeSpan? timeout,
        bool hideParameterValues,
        bool isTimeout,
        string providerMessage,
        Exception? innerException)
    {
        var exposed = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var formatted = new List<string>(parameters.Count);
        foreach (var (name, value) in parameters)
        {
            exposed[name] = hideParameterValues ? "***" : value;
            var shown = hideParameterValues ? "***" : FormatValue(value);
            formatted.Add($"@{name}={shown}");
        }

        var timeoutText = timeout is null || timeout == Timeout.InfiniteTimeSpan
            ? "none"
            : $"{timeout.Value.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms";
        var header = isTimeout
            ? $"Database command timed out after {timeoutText}: {providerMessage}"
            : $"Database command failed: {providerMessage}";
        var message = formatted.Count == 0
            ? $"{header}{Environment.NewLine}Command: {commandText}{Environment.NewLine}Parameters: (none){Environment.NewLine}Timeout: {timeoutText}"
            : $"{header}{Environment.NewLine}Command: {commandText}{Environment.NewLine}Parameters: {string.Join(", ", formatted)}{Environment.NewLine}Timeout: {timeoutText}";
        return new ElsieDbCommandException(commandText, exposed, timeout, isTimeout, message, innerException);
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => "<null>",
            DBNull => "<null>",
            string text => text,
            DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
            DateOnly dateOnly => dateOnly.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly timeOnly => timeOnly.ToString("O", CultureInfo.InvariantCulture),
            byte[] bytes => $"byte[{bytes.Length}]",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
    }
}
