using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PalServerLauncher.Config;

namespace PalServerLauncher.Core;

/// <summary>
/// Discovers and safely rewrites the text configuration files commonly shipped with Palworld mods.
/// This is intentionally format-tolerant: JSON, JSONC, INI, CFG, TOML, Lua, YAML, XML, properties,
/// and key/value text files are opened in their original files rather than converted or normalized.
/// </summary>
public sealed class ModConfigService
{
    private readonly ModService _modService;

    public ModConfigService(ModService modService)
    {
        _modService = modService;
    }

    public IReadOnlyList<string> Discover(ModEntry entry)
    {
        var roots = new List<string>();
        var folderName = !string.IsNullOrWhiteSpace(entry.FolderName)
            ? entry.FolderName
            : (!string.IsNullOrWhiteSpace(entry.WorkshopId) ? entry.WorkshopId : entry.PackageName);
        foreach (var bundleComponent in _modService.GetBundleIdentifiers(entry))
        {
            AddRoot(roots, Path.Combine(_modService.Ue4ssModsDir, bundleComponent));
            AddRoot(roots, Path.Combine(_modService.CustomUe4ssModsDir, bundleComponent));
            AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(_modService.Ue4ssModsDir), bundleComponent));
            AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(_modService.CustomUe4ssModsDir), bundleComponent));
            foreach (var root in _modService.PalSchemaPackageRoots)
            {
                AddRoot(roots, Path.Combine(root, bundleComponent));
                AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(root), bundleComponent));
            }
        }

        if (entry.EffectiveLayout.Equals("UE4SS", StringComparison.OrdinalIgnoreCase))
        {
            AddRoot(roots, Path.Combine(_modService.Ue4ssModsDir, folderName));
            AddRoot(roots, Path.Combine(_modService.CustomUe4ssModsDir, folderName));
            AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(_modService.Ue4ssModsDir), folderName));
            AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(_modService.CustomUe4ssModsDir), folderName));
        }
        else if (entry.EffectiveLayout.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
        {
            var packageName = !string.IsNullOrWhiteSpace(entry.PackageName) ? entry.PackageName : folderName;
            foreach (var root in _modService.PalSchemaPackageRoots)
            {
                AddRoot(roots, Path.Combine(root, packageName));
                AddRoot(roots, Path.Combine(ModService.DisabledComponentRoot(root), packageName));
            }
        }
        else if (!entry.EffectiveLayout.Equals("LoosePak", StringComparison.OrdinalIgnoreCase))
        {
            AddRoot(roots, Path.Combine(_modService.WorkshopDir, folderName));
            var custom = _modService.CustomModsDirectory;
            if (!string.IsNullOrWhiteSpace(custom))
                AddRoot(roots, Path.Combine(custom, folderName));
        }

        var files = roots
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            .Where(IsConfigCandidate)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return files;
    }

    public static bool IsConfigCandidate(string path)
    {
        var name = Path.GetFileName(path);
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name).ToLowerInvariant();

        if (name.Equals("Info.json", StringComparison.OrdinalIgnoreCase)
            || name.Equals("enabled.txt", StringComparison.OrdinalIgnoreCase)
            || name.Equals("disabled.txt", StringComparison.OrdinalIgnoreCase)
            || name.Equals("mods.txt", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("README", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("CHANGELOG", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase))
            return false;

        if (ext is ".ini" or ".cfg" or ".conf" or ".toml" or ".properties" or ".yaml" or ".yml" or ".xml")
            return true;

        if (ext is ".json" or ".jsonc")
            return true;

        if (ext == ".lua")
            return stem.Contains("config", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("setting", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("option", StringComparison.OrdinalIgnoreCase)
                || stem.Equals("main", StringComparison.OrdinalIgnoreCase) == false
                    && name.Contains("config", StringComparison.OrdinalIgnoreCase);

        if (ext == ".txt")
        {
            var lower = name.ToLowerInvariant();
            if (lower.Contains("config") || lower.Contains("setting") || lower.Contains("option"))
                return true;

            try
            {
                if (new FileInfo(path).Length <= 256 * 1024)
                {
                    var text = File.ReadAllText(path);
                    return text.Split('\n').Take(40).Any(line =>
                        line.Contains('=') && !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return false;
    }

    public static bool TryRead(string path, out string text, out bool hasUtf8Bom, out Encoding encoding, out string error)
    {
        text = "";
        hasUtf8Bom = false;
        encoding = new UTF8Encoding(false);
        error = "";
        try
        {
            var bytes = File.ReadAllBytes(path);
            hasUtf8Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            encoding = hasUtf8Bom ? new UTF8Encoding(true) : DetectEncoding(bytes);
            text = encoding.GetString(bytes);
            if (hasUtf8Bom)
                text = text.TrimStart('\ufeff');
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool Save(string path, string text, out string error)
    {
        error = "";
        try
        {
            if (!TryRead(path, out _, out _, out var encoding, out error))
                return false;

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var backup = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.{stamp}.bak");
            if (!File.Exists(backup))
                File.Copy(path, backup, overwrite: false);

            var temp = path + ".tmp";
            File.WriteAllText(temp, text, encoding);
            File.Replace(temp, path, destinationBackupFileName: null);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Encoding DetectEncoding(byte[] bytes)
    {
        if (bytes.Length >= 2)
        {
            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
                return new UnicodeEncoding(false, true);
            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
                return new UnicodeEncoding(true, true);
        }
        return new UTF8Encoding(false);
    }

    private static void AddRoot(List<string> roots, string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            roots.Add(path);
    }
}
