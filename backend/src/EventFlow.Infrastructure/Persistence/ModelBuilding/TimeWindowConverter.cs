using EventFlow.Domain.Common;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace EventFlow.Infrastructure.Persistence.ModelBuilding;

/// <summary>Maps <see cref="TimeWindow"/> to a half-open <c>tstzrange</c> <c>[start, end)</c>.</summary>
public sealed class TimeWindowConverter() : ValueConverter<TimeWindow, NpgsqlRange<DateTime>>(
    window => new NpgsqlRange<DateTime>(window.Start, true, window.End, false),
    range => new TimeWindow(
        DateTime.SpecifyKind(range.LowerBound, DateTimeKind.Utc),
        DateTime.SpecifyKind(range.UpperBound, DateTimeKind.Utc)));
