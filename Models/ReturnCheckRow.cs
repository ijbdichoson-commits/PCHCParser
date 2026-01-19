namespace PchcReturnIclViewer.Models;

public class ReturnCheckRow
{
    public string DIN { get; set; } = "";           // 15
    public string Serial { get; set; } = "";        // 10
    public string BRSTN { get; set; } = "";         // 9
    public string Account { get; set; } = "";       // 12
    public string TC { get; set; } = "";            // 3
    public string Amount { get; set; } = "";        // 12
    public string BOFDBRSTN { get; set; } = "";     // 9
    public string CreditAccount { get; set; } = ""; // 14
    public string BIN { get; set; } = "";           // 3
    public string ReasonCode { get; set; } = "";    // 1
}
