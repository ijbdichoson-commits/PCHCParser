using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PchcReturnIclViewer.Models;
using PchcReturnIclViewer.Services;

namespace PchcReturnIclViewer.Pages;

public class IndexModel : PageModel
{
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _cfg;
    private readonly IclReturnParser _parser;

    public IndexModel(IWebHostEnvironment env, IConfiguration cfg, IclReturnParser parser)
    {
        _env = env;
        _cfg = cfg;
        _parser = parser;
    }

    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    public ProcessResult? Result { get; set; }

    public string? ErrorMessage { get; set; }

    public void OnGet()
    {
        if (string.IsNullOrWhiteSpace(Token)) return;

        try
        {
            var resultPath = GetResultPath(Token);
            if (!System.IO.File.Exists(resultPath))
            {
                ErrorMessage = "Result not found (token expired or invalid). Please upload again.";
                return;
            }

            var json = System.IO.File.ReadAllText(resultPath);
            Result = JsonSerializer.Deserialize<ProcessResult>(json, JsonOptions())
                     ?? throw new InvalidOperationException("Could not read result json");
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    public async Task<IActionResult> OnPostAsync(IFormFile iclFile)
    {
        if (iclFile == null || iclFile.Length == 0)
        {
            ErrorMessage = "Please choose an ICL file.";
            return Page();
        }

        var ext = Path.GetExtension(iclFile.FileName);
        if (!string.Equals(ext, ".icl", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "Invalid file extension. Please upload a .ICL/.icl file.";
            return Page();
        }

        try
        {
            // cleanup old uploads
            var retentionHours = _cfg.GetValue<int>("Pchc:UploadRetentionHours", 24);
            _parser.CleanupOldUploads(Path.Combine(_env.WebRootPath, "uploads"), TimeSpan.FromHours(retentionHours));

            var token = Guid.NewGuid().ToString("N");
            var tokenDir = GetTokenDir(token);
            Directory.CreateDirectory(tokenDir);

            var iclPath = Path.Combine(tokenDir, SanitizeFileName(iclFile.FileName));
            await using (var fs = System.IO.File.Create(iclPath))
            {
                await iclFile.CopyToAsync(fs);
            }

            var result = await _parser.ProcessAsync(iclPath, _env.WebRootPath, token);

            var resultPath = GetResultPath(token);
            var json = JsonSerializer.Serialize(result, JsonOptions());
            await System.IO.File.WriteAllTextAsync(resultPath, json);

            return RedirectToPage(new { token });
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return Page();
        }
    }

    public IActionResult OnGetDownloadCsv(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return BadRequest("Missing token");

        var resultPath = GetResultPath(token);
        if (!System.IO.File.Exists(resultPath)) return NotFound("Result not found (token expired)");

        var json = System.IO.File.ReadAllText(resultPath);
        var result = JsonSerializer.Deserialize<ProcessResult>(json, JsonOptions());
        if (result == null) return NotFound("Result invalid");

        var csv = CsvExporter.ToCsv(result.Rows);
        var bytes = System.Text.Encoding.UTF8.GetBytes(csv);
        return File(bytes, "text/csv", $"return_check_report_{token}.csv");
    }

    private string GetTokenDir(string token) => Path.Combine(_env.WebRootPath, "uploads", token);
    private string GetResultPath(string token) => Path.Combine(GetTokenDir(token), "result.json");

    private static JsonSerializerOptions JsonOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static string SanitizeFileName(string fileName)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            fileName = fileName.Replace(c, '_');
        return fileName;
    }
}
