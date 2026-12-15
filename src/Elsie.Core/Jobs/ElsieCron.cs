using System.Globalization;

namespace Elsie.Jobs;

/// <summary>
/// Minimal 5-field cron expression (<c>minute hour day-of-month month day-of-week</c>) with
/// <c>*</c>, <c>*/n</c>, <c>a-b</c>, <c>a-b/n</c> and comma lists. Day-of-week 0/7 = Sunday.
/// </summary>
public sealed class ElsieCron
{
    private readonly bool[] _minutes = new bool[60];
    private readonly bool[] _hours = new bool[24];
    private readonly bool[] _days = new bool[32];
    private readonly bool[] _months = new bool[13];
    private readonly bool[] _weekdays = new bool[7];
    private readonly bool _dayWildcard;
    private readonly bool _weekdayWildcard;

    private ElsieCron(string expression, string[] fields)
    {
        Expression = expression;
        _dayWildcard = fields[2] == "*";
        _weekdayWildcard = fields[4] == "*";
        Fill(_minutes, fields[0], 0, 59);
        Fill(_hours, fields[1], 0, 23);
        Fill(_days, fields[2], 1, 31);
        Fill(_months, fields[3], 1, 12);
        Fill(_weekdays, fields[4], 0, 6, normalizeSunday: true);
    }

    /// <summary>The original expression.</summary>
    public string Expression { get; }

    /// <summary>Parse a cron expression; throws <see cref="FormatException"/> when invalid.</summary>
    public static ElsieCron Parse(string expression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        var fields = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (fields.Length != 5)
        {
            throw new FormatException("Cron expressions need 5 fields: minute hour day month weekday.");
        }

        return new ElsieCron(expression, fields);
    }

    /// <summary>Next matching minute strictly after <paramref name="after"/> (UTC), or null within 366 days.</summary>
    public DateTimeOffset? NextOccurrence(DateTimeOffset after)
    {
        var candidate = new DateTimeOffset(
            after.UtcDateTime.Year,
            after.UtcDateTime.Month,
            after.UtcDateTime.Day,
            after.UtcDateTime.Hour,
            after.UtcDateTime.Minute,
            0,
            TimeSpan.Zero).AddMinutes(1);
        var limit = candidate.AddDays(366);
        while (candidate < limit)
        {
            if (Matches(candidate))
            {
                return candidate;
            }

            candidate = candidate.AddMinutes(1);
        }

        return null;
    }

    private bool Matches(DateTimeOffset value)
    {
        if (!_minutes[value.Minute] || !_hours[value.Hour] || !_months[value.Month])
        {
            return false;
        }

        var dayMatch = _days[value.Day];
        var weekdayMatch = _weekdays[(int)value.DayOfWeek];
        // Standard cron: when both day fields are restricted, either may match.
        return _dayWildcard || _weekdayWildcard
            ? dayMatch && weekdayMatch
            : dayMatch || weekdayMatch;
    }

    private static void Fill(bool[] target, string field, int min, int max, bool normalizeSunday = false)
    {
        foreach (var part in field.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var step = 1;
            var range = part;
            var slash = part.IndexOf('/');
            if (slash >= 0)
            {
                range = part[..slash];
                if (!int.TryParse(part[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out step) || step <= 0)
                {
                    throw new FormatException($"Invalid cron step '{part}'.");
                }
            }

            int start;
            int end;
            if (range == "*")
            {
                start = min;
                end = max;
            }
            else
            {
                var dash = range.IndexOf('-');
                if (dash < 0)
                {
                    if (!int.TryParse(range, NumberStyles.None, CultureInfo.InvariantCulture, out start))
                    {
                        throw new FormatException($"Invalid cron value '{range}'.");
                    }

                    end = start;
                }
                else
                {
                    if (!int.TryParse(range[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out start) ||
                        !int.TryParse(range[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out end))
                    {
                        throw new FormatException($"Invalid cron range '{range}'.");
                    }
                }
            }

            if (normalizeSunday)
            {
                if (start == 7)
                {
                    start = 0;
                }

                if (end == 7)
                {
                    end = 0;
                }
            }

            if (start < min || end > max || start > end)
            {
                throw new FormatException($"Cron value '{part}' is out of range {min}-{max}.");
            }

            for (var i = start; i <= end; i += step)
            {
                target[i] = true;
            }
        }
    }
}
