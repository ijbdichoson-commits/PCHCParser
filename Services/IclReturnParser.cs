using System.Buffers.Binary;
using System.Text;
using PchcReturnIclViewer.Models;

namespace PchcReturnIclViewer.Services;

public class IclReturnParser
{
    private const int AsciiHeaderLen = 80;

    public record ParsedRecord(string Type, int Length, byte[] Bytes);

    public async Task<ProcessResult> ProcessAsync(string iclFilePath, string webRootPath, string token)
    {
        var bytes = await File.ReadAllBytesAsync(iclFilePath);

        // Parse record stream (length-prefixed)
        var (endian, records) = ParseLengthPrefixedRecords(bytes);

        // Group return items (31 + 32 + 33 + optional 35) and images (50/52)
        var result = new ProcessResult
        {
            LengthPrefixEndian = endian,
            MappingNotes = BuildMappingNotes()
        };

        var uploadsDir = Path.Combine(webRootPath, "uploads", token);
        Directory.CreateDirectory(uploadsDir);

        for (var i = 0; i < records.Count; i++)
        {
            if (records[i].Type != "31") continue;

            var r31 = records[i];
            var r32 = (i + 1 < records.Count && records[i + 1].Type == "32") ? records[i + 1] : null;
            var r33 = (r32 != null && i + 2 < records.Count && records[i + 2].Type == "33") ? records[i + 2] :
                      (r32 == null && i + 1 < records.Count && records[i + 1].Type == "33") ? records[i + 1] : null;

            // Optional 35 right after 33
            var nextIndex = i + 1;
            if (r32 != null) nextIndex++;
            if (r33 != null) nextIndex++;
            var has35 = (nextIndex < records.Count && records[nextIndex].Type == "35");
            if (has35) nextIndex++;

            // Build row from updated spec
            var row = new ReturnCheckRow
            {
                DIN = SliceAscii(r31.Bytes, 63, 77).Trim(),
                Serial = r33 != null ? SliceAscii(r33.Bytes, 21, 30).Trim() : "",
                BRSTN = (SliceAscii(r31.Bytes, 3, 10) + SliceAscii(r31.Bytes, 11, 11)).Trim(),
                Account = SliceAscii(r31.Bytes, 12, 23).Trim(),
                TC = SliceAscii(r31.Bytes, 24, 26).Trim(),
                Amount = SliceAscii(r31.Bytes, 39, 50).Trim(),
                BOFDBRSTN = r32 != null ? SliceAscii(r32.Bytes, 50, 58).Trim() : "",
                CreditAccount = r32 != null ? SliceAscii(r32.Bytes, 36, 49).Trim() : "",
                ReasonCode = SliceAscii(r31.Bytes, 51, 51).Trim(),
            };
            row.BIN = row.BOFDBRSTN.Length >= 3 ? row.BOFDBRSTN.Substring(0, 3) : "";

            result.Rows.Add(row);

            // Collect related images only for this return item
            // We treat consecutive (50,52) pairs after the addenda as belonging to this item until a new 31 or control record.
            while (nextIndex + 1 < records.Count && records[nextIndex].Type == "50" && records[nextIndex + 1].Type == "52")
            {
                var r50 = records[nextIndex];
                var r52 = records[nextIndex + 1];

                var side = SliceAscii(r50.Bytes, 32, 32).Trim() == "0" ? "front" : "rear";
                var fmt = SliceAscii(r50.Bytes, 21, 22).Trim();
                var comp = SliceAscii(r50.Bytes, 23, 24).Trim();
                var expectedSize = int.TryParse(SliceAscii(r50.Bytes, 25, 31).Trim(), out var sz) ? sz : 0;

                var (imageBytes, ext) = ExtractImageBytesFrom52(r52.Bytes, expectedSize);

                var fileName = $"{row.DIN}_{side}_fmt{fmt}_cmp{comp}_{Guid.NewGuid():N}.{ext}";
                var filePath = Path.Combine(uploadsDir, fileName);
                await File.WriteAllBytesAsync(filePath, imageBytes);

                result.Images.Add(new ImageInfo
                {
                    FileName = fileName,
                    Url = $"/uploads/{token}/{fileName}",
                    Side = side,
                    FormatIndicator = fmt,
                    Compression = comp
                });

                nextIndex += 2;
            }

            // Move outer loop forward to avoid re-reading this same group
            i = nextIndex - 1;
        }

        if (result.Rows.Count == 0)
        {
            throw new InvalidOperationException("No Return Records (Type 31) were found in the file.");
        }

        return result;
    }

    public void CleanupOldUploads(string uploadsRoot, TimeSpan retention)
    {
        try
        {
            if (!Directory.Exists(uploadsRoot)) return;
            var now = DateTimeOffset.UtcNow;

            foreach (var dir in Directory.EnumerateDirectories(uploadsRoot))
            {
                try
                {
                    var info = new DirectoryInfo(dir);
                    var age = now - info.CreationTimeUtc;
                    if (age > retention)
                        info.Delete(recursive: true);
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private static string BuildMappingNotes() =>
@"Updated Return Check Report mapping

DIN (15)         = Type 31: ECE Institution Item Sequence Number (pos 63–77)
Serial (10)      = Type 33: Serial (pos 21–30)  [10-digit extraction avoids overlap seen in some tables]
BRSTN (9)        = Type 31: Payor Routing (03–10) + Check Digit (11)
Account (12)     = Type 31: Account (12–23)
TC (3)           = Type 31: TC (24–26)
Amount (12)      = Type 31: Check Amount (39–50)
BOFD-BRSTN (9)   = Type 32: BOFD Deposit Branch (50–58)
Credit Account(14)= Type 32: Deposit Account Number at BOFD (36–49)
BIN (3)          = Derived: first 3 digits of BOFD-BRSTN
Reason Code (1)  = Type 31: Return Reason (pos 51)

Images
- Type 50 provides ImageViewDataSize (pos 25–31), side (pos 32), format (21–22), compression (23–24).
- Type 52 contains an 80-byte ASCII header followed by payload.
- We locate the TIFF/JPEG magic signature in the payload and then copy ImageViewDataSize bytes.";

    private static (string Endian, List<ParsedRecord> Records) ParseLengthPrefixedRecords(byte[] data)
    {
        // Try little-endian first; if invalid stream, fall back to big-endian.
        if (TryParse(data, littleEndian: true, out var recordsLe))
            return ("little", recordsLe);
        if (TryParse(data, littleEndian: false, out var recordsBe))
            return ("big", recordsBe);
        throw new InvalidOperationException("Unable to parse length-prefixed records (neither little nor big endian length fields worked).");
    }

    private static bool TryParse(byte[] data, bool littleEndian, out List<ParsedRecord> records)
    {
        records = new List<ParsedRecord>();
        var i = 0;
        while (i + 4 <= data.Length)
        {
            var len = littleEndian
                ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i, 4))
                : BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(i, 4));
            i += 4;

            if (len <= 0 || len > data.Length - i) return false;
            var rec = data.AsSpan(i, len).ToArray();
            i += len;

            if (rec.Length < 2) return false;
            var type = Encoding.ASCII.GetString(rec, 0, 2);
            if (!char.IsDigit(type[0]) || !char.IsDigit(type[1])) return false;

            records.Add(new ParsedRecord(type, len, rec));
        }

        return i == data.Length;
    }

    private static string SliceAscii(byte[] rec, int start1, int end1)
    {
        // 1-based inclusive
        var start0 = start1 - 1;
        var len = end1 - start1 + 1;
        if (start0 < 0 || start0 + len > rec.Length) return "";
        return Encoding.ASCII.GetString(rec, start0, len);
    }

    private static (byte[] ImageBytes, string Ext) ExtractImageBytesFrom52(byte[] rec52, int expectedSize)
    {
        if (rec52.Length <= AsciiHeaderLen)
            return (Array.Empty<byte>(), "bin");

        var payload = rec52.AsSpan(AsciiHeaderLen).ToArray();
        var searchLen = Math.Min(payload.Length, 2048);
        var search = payload.AsSpan(0, searchLen);

        int start = 0;

        // TIFF signature
        for (var off = 0; off + 4 <= search.Length; off++)
        {
            var sig = search.Slice(off, 4);
            if (sig.SequenceEqual(new byte[] { (byte)'I', (byte)'I', (byte)'*', 0x00 }) ||
                sig.SequenceEqual(new byte[] { (byte)'M', (byte)'M', 0x00, (byte)'*' }))
            {
                start = off;
                break;
            }
        }

        // JPEG SOI
        if (start == 0)
        {
            for (var off = 0; off + 3 <= search.Length; off++)
            {
                if (search[off] == 0xFF && search[off + 1] == 0xD8 && search[off + 2] == 0xFF)
                {
                    start = off;
                    break;
                }
            }
        }

        var remaining = payload.Length - start;
        var take = expectedSize > 0 ? Math.Min(expectedSize, remaining) : remaining;
        var imageBytes = payload.AsSpan(start, take).ToArray();

        var ext = "bin";
        if (imageBytes.Length >= 4)
        {
            if (imageBytes[0] == (byte)'I' && imageBytes[1] == (byte)'I' && imageBytes[2] == (byte)'*' && imageBytes[3] == 0x00)
                ext = "tif";
            else if (imageBytes[0] == (byte)'M' && imageBytes[1] == (byte)'M' && imageBytes[2] == 0x00 && imageBytes[3] == (byte)'*')
                ext = "tif";
            else if (imageBytes.Length >= 2 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8)
                ext = "jpg";
        }

        return (imageBytes, ext);
    }
}
