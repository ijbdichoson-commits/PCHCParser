namespace PchcReturnIclViewer.Models;

public class ProcessResult
{
    public string LengthPrefixEndian { get; set; } = "";
    public List<ReturnCheckRow> Rows { get; set; } = new();
    public List<ImageInfo> Images { get; set; } = new();
    public string MappingNotes { get; set; } = "";
}
