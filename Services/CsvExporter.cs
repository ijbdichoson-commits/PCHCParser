using System.Text;
using PchcReturnIclViewer.Models;

namespace PchcReturnIclViewer.Services;

public static class CsvExporter
{
    public static string ToCsv(IEnumerable<ReturnCheckRow> rows)
    {
        static string Esc(string s)
        {
            if (s.Contains('"') || s.Contains(',') || s.Contains('\n') || s.Contains('\r'))
                return '"' + s.Replace("\"", "\"\"") + '"';
            return s;
        }

        var sb = new StringBuilder();
        sb.AppendLine("DIN,Serial,BRSTN,Account,TC,Amount,BOFD-BRSTN,Credit Account,BIN,Reason Code");
        foreach (var r in rows)
        {
            sb.Append(Esc(r.DIN)).Append(',')
              .Append(Esc(r.Serial)).Append(',')
              .Append(Esc(r.BRSTN)).Append(',')
              .Append(Esc(r.Account)).Append(',')
              .Append(Esc(r.TC)).Append(',')
              .Append(Esc(r.Amount)).Append(',')
              .Append(Esc(r.BOFDBRSTN)).Append(',')
              .Append(Esc(r.CreditAccount)).Append(',')
              .Append(Esc(r.BIN)).Append(',')
              .Append(Esc(r.ReasonCode))
              .AppendLine();
        }
        return sb.ToString();
    }
}
