using System.Globalization;

namespace Elsie.Data;

internal static class ElsieValueConverter
{
    public static object? Convert(object? value, Type targetType, string columnName)
    {
        var underlying = Nullable.GetUnderlyingType(targetType);
        var nullable = underlying is not null || !targetType.IsValueType;

        if (value is null or DBNull)
        {
            if (nullable)
            {
                return null;
            }

            throw new ElsieDataMappingException(
                columnName,
                targetType,
                $"Column '{columnName}' is NULL but target type '{targetType.FullName}' is not nullable.");
        }

        var type = underlying ?? targetType;
        if (type == typeof(object))
        {
            return value;
        }

        if (type.IsInstanceOfType(value))
        {
            return value;
        }

        try
        {
            if (type.IsEnum)
            {
                if (value is string enumText)
                {
                    return Enum.Parse(type, enumText, ignoreCase: true);
                }

                var numeric = System.Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture);
                return Enum.ToObject(type, numeric!);
            }

            if (type == typeof(Guid))
            {
                return value switch
                {
                    string text => Guid.Parse(text),
                    byte[] bytes when bytes.Length == 16 => new Guid(bytes),
                    _ => throw new FormatException("Expected a GUID string or 16-byte array.")
                };
            }

            if (type == typeof(DateTime))
            {
                return value switch
                {
                    DateTime dateTime => dateTime,
                    DateTimeOffset offset => offset.DateTime,
                    string text => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    _ => System.Convert.ToDateTime(value, CultureInfo.InvariantCulture)
                };
            }

            if (type == typeof(DateTimeOffset))
            {
                return value switch
                {
                    DateTimeOffset offset => offset,
                    DateTime dateTime => new DateTimeOffset(dateTime),
                    string text => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    _ => System.Convert.ToDateTime(value, CultureInfo.InvariantCulture)
                };
            }

            if (type == typeof(DateOnly))
            {
                return value switch
                {
                    DateOnly dateOnly => dateOnly,
                    DateTime dateTime => DateOnly.FromDateTime(dateTime),
                    DateTimeOffset offset => DateOnly.FromDateTime(offset.DateTime),
                    string text => DateOnly.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None),
                    _ => throw new FormatException("Expected a date string or DateTime.")
                };
            }

            if (type == typeof(TimeOnly))
            {
                return value switch
                {
                    TimeOnly timeOnly => timeOnly,
                    TimeSpan timeSpan => TimeOnly.FromTimeSpan(timeSpan),
                    DateTime dateTime => TimeOnly.FromDateTime(dateTime),
                    string text => TimeOnly.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None),
                    _ => throw new FormatException("Expected a time string, TimeSpan or DateTime.")
                };
            }

            if (type == typeof(TimeSpan))
            {
                return value switch
                {
                    TimeSpan timeSpan => timeSpan,
                    string text => TimeSpan.Parse(text, CultureInfo.InvariantCulture),
                    _ => throw new FormatException("Expected a TimeSpan or string.")
                };
            }

            if (type == typeof(decimal))
            {
                return value switch
                {
                    decimal number => number,
                    string text => decimal.Parse(text, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture),
                    _ => System.Convert.ToDecimal(value, CultureInfo.InvariantCulture)
                };
            }

            if (type == typeof(bool))
            {
                return value switch
                {
                    bool flag => flag,
                    string text when bool.TryParse(text, out var parsed) => parsed,
                    string text when text == "1" => true,
                    string text when text == "0" => false,
                    _ => System.Convert.ToBoolean(value, CultureInfo.InvariantCulture)
                };
            }

            if (type == typeof(string))
            {
                return System.Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            if (type == typeof(char) && value is string single && single.Length == 1)
            {
                return single[0];
            }

            return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            throw new ElsieDataMappingException(
                columnName,
                targetType,
                $"Column '{columnName}' value '{value}' cannot be converted to '{targetType.FullName}'.",
                ex);
        }
    }
}
