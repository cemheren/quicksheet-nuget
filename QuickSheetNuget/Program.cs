using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace QuickSheetNuget;

class Program
{
    static readonly HttpClient Http = new();
    static readonly Dictionary<string, (string[] lines, DateTime fetched)> Cache = new();
    static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);
    static string? _activationId;
    static int _anchorRow, _anchorCol;

    static async Task Main()
    {
        Http.DefaultRequestHeaders.Add("User-Agent", "QuickSheetNuget/1.0");
        string? line;
        Task? pendingTask = null;
        while ((line = Console.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                switch (type)
                {
                    case "init":
                        Console.WriteLine("{\"type\":\"register\",\"prefix\":\"nuget\"}");
                        break;
                    case "activate":
                        _activationId = root.TryGetProperty("id", out var id) ? id.GetString() : null;
                        var anchor = root.TryGetProperty("anchor", out var a) ? a : default;
                        _anchorRow = anchor.TryGetProperty("row", out var ar) ? ar.GetInt32() : 0;
                        _anchorCol = anchor.TryGetProperty("col", out var ac) ? ac.GetInt32() : 0;
                        var paramsEl = root.TryGetProperty("params", out var p) ? p : default;
                        string query = "";
                        if (paramsEl.ValueKind == JsonValueKind.Array && paramsEl.GetArrayLength() > 0)
                            query = paramsEl[0].GetString() ?? "";
                        else if (root.TryGetProperty("value", out var v))
                            query = v.GetString() ?? "";
                        if (query.StartsWith("nuget:", StringComparison.OrdinalIgnoreCase))
                            query = query.Substring(6).Trim();
                        string q = query;
                        pendingTask = HandleQuery(q);
                        break;
                }
            }
            catch { }
        }
        if (pendingTask != null)
            await pendingTask;
    }

    static async Task HandleQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            WriteCells(new[] { "Usage: nuget: Newtonsoft.Json  or  nuget: search logging" });
            return;
        }

        try
        {
            string[] lines;
            if (query.StartsWith("search ", StringComparison.OrdinalIgnoreCase))
                lines = await SearchPackages(query.Substring(7).Trim());
            else
                lines = await LookupPackage(query.Trim());
            WriteCells(lines);
        }
        catch (Exception ex)
        {
            WriteCells(new[] { $"Error: {ex.Message}" });
        }
    }

    static async Task<string[]> LookupPackage(string packageId)
    {
        if (Cache.TryGetValue(packageId, out var cached) && DateTime.UtcNow - cached.fetched < CacheTtl)
            return cached.lines;

        // NuGet V3 registration API
        string indexUrl = $"https://api.nuget.org/v3/registration5-semver1/{packageId.ToLowerInvariant()}/index.json";
        var response = await Http.GetAsync(indexUrl);
        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode == 404)
                return await SearchPackages(packageId);
            return new[] { $"HTTP {(int)response.StatusCode} for {packageId}" };
        }

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Get latest version from last page
        var items = root.GetProperty("items");
        int pageCount = items.GetArrayLength();
        if (pageCount == 0) return new[] { $"No versions found for {packageId}" };

        var lastPage = items[pageCount - 1];
        JsonElement catalogEntries;

        // Some pages are inlined, some need fetching
        if (lastPage.TryGetProperty("items", out var pageItems) && pageItems.GetArrayLength() > 0)
        {
            catalogEntries = pageItems;
        }
        else
        {
            string pageUrl = lastPage.GetProperty("@id").GetString()!;
            var pageJson = await Http.GetStringAsync(pageUrl);
            using var pageDoc = JsonDocument.Parse(pageJson);
            catalogEntries = pageDoc.RootElement.GetProperty("items").Clone();
        }

        int entryCount = catalogEntries.GetArrayLength();
        if (entryCount == 0) return new[] { $"No entries for {packageId}" };

        var latestEntry = catalogEntries[entryCount - 1];
        var catalog = latestEntry.TryGetProperty("catalogEntry", out var ce) ? ce : latestEntry;

        string version = catalog.TryGetProperty("version", out var ver) ? ver.GetString() ?? "?" : "?";
        string description = catalog.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
        string authors = catalog.TryGetProperty("authors", out var auth) ? auth.GetString() ?? "" : "";
        string license = "";
        if (catalog.TryGetProperty("licenseExpression", out var lic))
            license = lic.GetString() ?? "";
        else if (catalog.TryGetProperty("licenseUrl", out var licUrl))
            license = licUrl.GetString() ?? "";

        // Count total versions
        int totalVersions = 0;
        for (int i = 0; i < pageCount; i++)
        {
            if (items[i].TryGetProperty("count", out var cnt))
                totalVersions += cnt.GetInt32();
        }

        // Get download count from search API
        string downloads = "?";
        try
        {
            string searchUrl = $"https://api.nuget.org/v3-flatcontainer/{packageId.ToLowerInvariant()}/index.json";
            var versionsJson = await Http.GetStringAsync(searchUrl);
            using var versionsDoc = JsonDocument.Parse(versionsJson);
            var allVersions = versionsDoc.RootElement.GetProperty("versions");
            // Use search for download count
            string dlUrl = $"https://azuresearch-usnc.nuget.org/query?q=packageid:{Uri.EscapeDataString(packageId)}&take=1";
            var dlJson = await Http.GetStringAsync(dlUrl);
            using var dlDoc = JsonDocument.Parse(dlJson);
            var dlData = dlDoc.RootElement.GetProperty("data");
            if (dlData.GetArrayLength() > 0)
            {
                var dlPkg = dlData[0];
                if (dlPkg.TryGetProperty("totalDownloads", out var td))
                    downloads = FormatNumber(td.GetInt64());
            }
        }
        catch { }

        // Truncate description
        if (description.Length > 80)
            description = description.Substring(0, 77) + "...";

        var lines = new List<string>
        {
            $"📦 {packageId}",
            $"Version:    {version}",
            $"Versions:   {totalVersions} total",
            $"Downloads:  {downloads}",
        };
        if (!string.IsNullOrEmpty(authors)) lines.Add($"Authors:    {authors}");
        if (!string.IsNullOrEmpty(license)) lines.Add($"License:    {license}");
        if (!string.IsNullOrEmpty(description)) lines.Add($"");
        if (!string.IsNullOrEmpty(description)) lines.Add(description);
        lines.Add($"");
        lines.Add($"Install:");
        lines.Add($"  dotnet add package {packageId} --version {version}");
        lines.Add($"");
        lines.Add($"PackageReference:");
        lines.Add($"  <PackageReference Include=\"{packageId}\" Version=\"{version}\" />");

        var result = lines.ToArray();
        Cache[packageId] = (result, DateTime.UtcNow);
        return result;
    }

    static async Task<string[]> SearchPackages(string term)
    {
        string cacheKey = $"search:{term}";
        if (Cache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.fetched < CacheTtl)
            return cached.lines;

        string url = $"https://azuresearch-usnc.nuget.org/query?q={Uri.EscapeDataString(term)}&take=8";
        var json = await Http.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement.GetProperty("data");
        int totalHits = doc.RootElement.TryGetProperty("totalHits", out var th) ? th.GetInt32() : 0;

        var lines = new List<string> { $"NuGet: \"{term}\" ({totalHits} found)" };
        lines.Add("");

        int count = Math.Min(8, data.GetArrayLength());
        for (int i = 0; i < count; i++)
        {
            var pkg = data[i];
            string id = pkg.TryGetProperty("id", out var idv) ? idv.GetString() ?? "" : "";
            string ver = pkg.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            long dl = pkg.TryGetProperty("totalDownloads", out var d) ? d.GetInt64() : 0;
            lines.Add($"{id}  v{ver}  ↓{FormatNumber(dl)}");
        }

        var result = lines.ToArray();
        Cache[cacheKey] = (result, DateTime.UtcNow);
        return result;
    }

    static string FormatNumber(long n)
    {
        if (n >= 1_000_000_000) return $"{n / 1_000_000_000.0:F1}B";
        if (n >= 1_000_000) return $"{n / 1_000_000.0:F1}M";
        if (n >= 1_000) return $"{n / 1_000.0:F1}K";
        return n.ToString();
    }

    static void WriteCells(string[] lines)
    {
        if (_activationId == null) return;
        var cells = new List<object>();
        for (int i = 0; i < lines.Length; i++)
            cells.Add(new { r = _anchorRow + i, c = _anchorCol, v = lines[i] });

        var msg = JsonSerializer.Serialize(new
        {
            type = "write",
            id = _activationId,
            cells
        });
        Console.WriteLine(msg);
    }
}
