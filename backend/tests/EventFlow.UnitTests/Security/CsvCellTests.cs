using EventFlow.Infrastructure.Attendance;
using FluentAssertions;

namespace EventFlow.UnitTests.Security;

/// <summary>CSV injection: a cell a spreadsheet could read as a formula is prefixed with an apostrophe; RFC 4180 quoting is kept. Used by both CSV exports.</summary>
public class CsvCellTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+cmd|' /C calc'!A0", "'+cmd|' /C calc'!A0")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tHYPERLINK", "'\tHYPERLINK")]
    [InlineData("=HYPERLINK(\"http://evil\",\"x\")", "\"'=HYPERLINK(\"\"http://evil\"\",\"\"x\"\")\"")]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\r\nline2", "\"line1\r\nline2\"")]
    [InlineData("", "")]
    public void A_cell_is_neutralized_and_quoted(string value, string expected) =>
        AttendeeExportService.Cell(value).Should().Be(expected);

    [Fact]
    public void No_generated_cell_starts_with_a_formula_character_or_breaks_the_row()
    {
        var random = new Random(18);
        const string alphabet = "=+-@\t\r\n,\" abc123|!'";
        for (var i = 0; i < 5000; i++)
        {
            var value = new string(Enumerable.Range(0, random.Next(0, 12)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
            var cell = AttendeeExportService.Cell(value);
            var unquoted = cell.StartsWith('"') ? cell[1..] : cell;
            unquoted.Should().NotStartWith("=").And.NotStartWith("+").And.NotStartWith("-").And.NotStartWith("@").And.NotStartWith("\t").And.NotStartWith("\r");
            if (cell.StartsWith('"'))
            {
                cell.Should().EndWith("\"");
                cell[1..^1].Replace("\"\"", string.Empty, StringComparison.Ordinal).Should().NotContain("\"");
            }
            else
            {
                cell.IndexOfAny([',', '"', '\r', '\n']).Should().Be(-1);
            }
        }
    }
}
