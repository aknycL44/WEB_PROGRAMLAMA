using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using PatiRota.Web.Contracts;
using PatiRota.Web.Services;
using Xunit;

namespace PatiRota.Tests;

public sealed class ReportCsvExporterTests
{
    [Fact]
    public void Export_preserves_Turkish_quotes_separators_and_newlines_as_a_single_cell()
    {
        const string name = "Muayene; \"özel\"\r\nİç hastalıkları + kontrol";
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var bytes = ReportCsvExporter.Export([new ReportRowDto(1, name, 12, 9, 1234.56m)]);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
            using var parser = Parser(bytes);
            Assert.Equal(new[] { "Hizmet", "Toplam randevu", "Tamamlanan", "Gelir (TRY)" }, parser.ReadFields());
            Assert.Equal(new[] { name, "12", "9", "1234,56" }, parser.ReadFields());
            Assert.True(parser.EndOfData);
            Assert.EndsWith("\r\n", Encoding.UTF8.GetString(bytes));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData("=1+2\";=3+4")]
    [InlineData("+1+2")]
    [InlineData("-1+2")]
    [InlineData("@SUM(1;2)")]
    [InlineData("  =1+2")]
    [InlineData("\t=1+2")]
    [InlineData("\r\n=1+2")]
    [InlineData("＝1+2")]
    [InlineData("＋1+2")]
    [InlineData("－1+2")]
    [InlineData("＠SUM(1;2)")]
    public void Formula_like_names_get_a_text_prefix_without_creating_extra_columns(string name)
    {
        var row = new ReportRowDto(1, name, 0, 0, 0m);
        using var parser = Parser(ReportCsvExporter.Export([row]));
        parser.ReadFields();
        Assert.Equal(new[] { "\t" + name, "0", "0", "0,00" }, parser.ReadFields());
        Assert.True(parser.EndOfData);
        Assert.Equal(name, row.ServiceName);
    }

    [Fact]
    public void An_empty_report_still_contains_a_header()
    {
        using var parser = Parser(ReportCsvExporter.Export([]));
        Assert.Equal(4, parser.ReadFields()!.Length);
        Assert.True(parser.EndOfData);
    }

    private static TextFieldParser Parser(byte[] bytes)
    {
        var parser = new TextFieldParser(new MemoryStream(bytes), Encoding.UTF8, detectEncoding: true)
        { TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(";");
        return parser;
    }
}
