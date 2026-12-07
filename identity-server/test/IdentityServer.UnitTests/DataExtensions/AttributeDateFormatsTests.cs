// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Globalization;
using Duende.IdentityServer.DataExtensions.Internal;

namespace IdentityServer.UnitTests.DataExtensions;

public static class AttributeDateFormatsTests
{
    [Fact]
    public static void format_date_gives_yyyy_mm_dd() =>
        AttributeDateFormats.Format(new DateOnly(2026, 1, 2)).ShouldBe("2026-01-02");

    [Fact]
    public static void format_datetime_omits_a_zero_fraction()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        AttributeDateFormats.Format(value).ShouldBe("2026-01-01T00:00:00+00:00");
    }

    [Fact]
    public static void format_datetime_trims_a_partial_fraction()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1230000);
        AttributeDateFormats.Format(value).ShouldBe("2026-01-01T00:00:00.123+00:00");
    }

    [Fact]
    public static void format_datetime_keeps_a_full_7_digit_fraction()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        AttributeDateFormats.Format(value).ShouldBe("2026-01-01T00:00:00.1234567+00:00");
    }

    [Fact]
    public static void format_datetime_keeps_a_non_zero_offset()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(-5));
        AttributeDateFormats.Format(value).ShouldBe("2026-01-01T00:00:00-05:00");
    }

    [Theory]
    [InlineData("2026-01-02", true)]
    [InlineData("2026-1-2", false)]
    [InlineData("01/02/2026", false)]
    [InlineData("not-a-date", false)]
    [InlineData("", false)]
    public static void try_parse_date_accepts_only_yyyy_mm_dd(string text, bool expected) =>
        AttributeDateFormats.TryParseDate(text, out _).ShouldBe(expected);

    [Theory]
    [InlineData("2026-01-01T00:00:00+00:00", true)]
    [InlineData("2026-01-01T00:00:00Z", true)]
    [InlineData("2026-01-01T00:00:00.1234567+00:00", true)]
    [InlineData("2026-01-01T00:00:00.123+00:00", true)]
    [InlineData("2026-01-01T00:00:00", false)]
    [InlineData("not-a-datetime", false)]
    public static void try_parse_datetime_requires_an_explicit_offset(string text, bool expected) =>
        AttributeDateFormats.TryParseDateTime(text, out _).ShouldBe(expected);

    [Fact]
    public static void try_parse_datetime_reads_the_old_o_text_and_the_system_text_json_text_as_the_same_instant()
    {
        var value = new DateTimeOffset(2026, 1, 1, 12, 30, 45, TimeSpan.Zero).AddTicks(1234567);
        var oldText = value.ToString("O", CultureInfo.InvariantCulture);
        var newText = AttributeDateFormats.Format(value);

        AttributeDateFormats.TryParseDateTime(oldText, out var fromOld).ShouldBeTrue();
        AttributeDateFormats.TryParseDateTime(newText, out var fromNew).ShouldBeTrue();

        fromOld.ShouldBe(value);
        fromNew.ShouldBe(value);
    }

    [Fact]
    public static void try_parse_datetime_reads_z_as_a_zero_offset()
    {
        AttributeDateFormats.TryParseDateTime("2026-01-01T00:00:00Z", out var value).ShouldBeTrue();
        value.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        value.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public static void try_parse_input_datetime_reads_z_as_a_zero_offset()
    {
        AttributeDateFormats.TryParseInputDateTime("2026-01-01T00:00:00Z", out var value).ShouldBeTrue();
        value.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        value.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData("05/06/2024", true, 2024, 5, 6)]
    [InlineData("2024-05-06", false, 0, 0, 0)]
    public static void try_parse_legacy_top_level_date_accepts_only_mm_dd_yyyy(string text, bool expected, int year, int month, int day)
    {
        var result = AttributeDateFormats.TryParseLegacyTopLevelDate(text, out var value);
        result.ShouldBe(expected);
        if (expected)
        {
            value.ShouldBe(new DateOnly(year, month, day));
        }
    }

    [Theory]
    [InlineData("05/06/2024 12:30:00 +00:00", true)]
    [InlineData("05/06/2024 12:30:00", false)]
    [InlineData("2024-05-06T12:30:00+00:00", false)]
    public static void try_parse_legacy_top_level_datetime_requires_the_legacy_shape(string text, bool expected) =>
        AttributeDateFormats.TryParseLegacyTopLevelDateTime(text, out _).ShouldBe(expected);

    [Fact]
    public static void try_parse_input_datetime_reads_a_value_without_an_offset_as_utc()
    {
        var expected = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        AttributeDateFormats.TryParseInputDateTime("2026-01-01T00:00:00", out var value).ShouldBeTrue();

        value.ShouldBe(expected);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public static void try_parse_input_datetime_without_an_offset_is_culture_independent(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            AttributeDateFormats.TryParseInputDateTime("2026-01-01T00:00:00", out var value).ShouldBeTrue();
            value.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public static void try_parse_input_datetime_without_an_offset_is_independent_of_the_local_time_zone()
    {
        var originalTimeZone = TimeZoneInfo.Local;
        _ = originalTimeZone; // the local time zone can't be overridden in-process; this documents the intent.

        AttributeDateFormats.TryParseInputDateTime("2026-01-01T00:00:00", out var value).ShouldBeTrue();

        value.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        value.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public static void try_parse_input_datetime_keeps_an_explicit_offset()
    {
        AttributeDateFormats.TryParseInputDateTime("2026-01-01T00:00:00+02:00", out var value).ShouldBeTrue();

        value.ShouldBe(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)));
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.1234567Z", "2026-01-01T10:00:00.1234567+00:00")]
    [InlineData("2026-01-01T10:00:00.123456700Z", "2026-01-01T10:00:00.1234567+00:00")]
    [InlineData("2026-01-01T10:00:00.12345678Z", "2026-01-01T10:00:00.1234568+00:00")]
    [InlineData("2026-01-01T10:00:00.123456789Z", "2026-01-01T10:00:00.1234568+00:00")]
    [InlineData("2026-01-01T10:00:00.123456700+02:00", "2026-01-01T10:00:00.1234567+02:00")]
    [InlineData("2026-01-01T10:00:00.123456700", "2026-01-01T10:00:00.1234567+00:00")]
    public static void try_parse_input_datetime_rounds_a_fraction_of_more_than_7_digits_to_7(string text, string expectedFormatted)
    {
        AttributeDateFormats.TryParseInputDateTime(text, out var value).ShouldBeTrue();

        AttributeDateFormats.Format(value).ShouldBe(expectedFormatted);
    }

    [Fact]
    public static void try_parse_input_datetime_rounding_carries_into_the_next_second()
    {
        AttributeDateFormats.TryParseInputDateTime("2026-01-01T10:00:00.99999999Z", out var value).ShouldBeTrue();

        value.ShouldBe(new DateTimeOffset(2026, 1, 1, 10, 0, 1, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00.12345678+00:00", false)]
    [InlineData("2026-01-01T00:00:00.12345678Z", false)]
    public static void try_parse_datetime_stored_still_rejects_8_or_more_fractional_digits(string text, bool expected) =>
        AttributeDateFormats.TryParseDateTime(text, out _).ShouldBe(expected);

    [Theory]
    [InlineData("9999-12-31T23:59:59.99999999Z")]
    [InlineData("9999-12-31T22:59:59.99999999-01:00")]
    public static void try_parse_input_datetime_rejects_a_fraction_that_would_round_past_the_largest_representable_value(string text)
    {
        AttributeDateFormats.TryParseInputDateTime(text, out var value).ShouldBeFalse();
        value.ShouldBe(default);
    }

    [Fact]
    public static void try_parse_input_datetime_rounds_the_largest_representable_value_down()
    {
        AttributeDateFormats.TryParseInputDateTime("9999-12-31T23:59:59.99999994Z", out var value).ShouldBeTrue();

        value.ShouldBe(DateTimeOffset.MaxValue);
    }

    [Fact]
    public static void format_invariant_formats_each_scalar_type()
    {
        AttributeDateFormats.FormatInvariant(true).ShouldBe("true");
        AttributeDateFormats.FormatInvariant(false).ShouldBe("false");
        AttributeDateFormats.FormatInvariant(42).ShouldBe("42");
        AttributeDateFormats.FormatInvariant(9.50m).ShouldBe("9.50");
        AttributeDateFormats.FormatInvariant("hello").ShouldBe("hello");
        AttributeDateFormats.FormatInvariant(new DateOnly(2026, 1, 2)).ShouldBe("2026-01-02");
        AttributeDateFormats.FormatInvariant(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
            .ShouldBe("2026-01-01T00:00:00+00:00");
    }
}
