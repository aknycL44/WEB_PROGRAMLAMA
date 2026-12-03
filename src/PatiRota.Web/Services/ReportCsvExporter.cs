using System.Globalization;
using System.Text;
using PatiRota.Web.Contracts;

namespace PatiRota.Web.Services;

// Presentation only: callers obtain authorized, filtered rows from ClinicService.
public static class ReportCsvExporter
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static byte[] Export(IEnumerable<ReportRowDto> rows)
    {
        var csv = new StringBuilder("\"Hizmet\";\"Toplam randevu\";\"Tamamlanan\";\"Gelir (TRY)\"\r\n");
        foreach (var row in rows)
        {
            csv.Append(Quote(ServiceName(row.ServiceName))).Append(';')
                .Append(Quote(row.AppointmentCount.ToString(CultureInfo.InvariantCulture))).Append(';')
                .Append(Quote(row.CompletedCount.ToString(CultureInfo.InvariantCulture))).Append(';')
                .Append(Quote(row.Revenue.ToString("0.00", Turkish))).Append("\r\n");
        }
        // BOM helps spreadsheet applications recognize Turkish characters.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static string ServiceName(string value)
    {
        // Excel-oriented formula mitigation inside the quoted field; retain the original DB value.
        // https://community.owasp.org/attacks/CSV_Injection
        var first = value.FirstOrDefault(c => !char.IsWhiteSpace(c) && !char.IsControl(c));
        var formula = first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠';
        return formula || (value.Length > 0 && char.IsControl(value[0])) ? "\t" + value : value;
    }
}
