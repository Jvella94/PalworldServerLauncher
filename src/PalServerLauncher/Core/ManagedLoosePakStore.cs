using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace PalServerLauncher.Core;

internal sealed class ManagedLoosePakStore(string serverRoot, string serverPaks)
{
    private sealed class Manifest
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, string?> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal string SourceDirectory => Path.Combine(serverRoot, "managed-loose-paks");
    private string ManifestPath => Path.Combine(serverRoot, ".palworld-server-paks.json");

    internal void Reconcile(IReadOnlyDictionary<string, bool> states)
    {
        using var sync = AcquireLock();
        var manifest = LoadManifest();
        ValidateDirectory(SourceDirectory);
        ValidateDirectory(serverPaks);
        var staged = Enumerate(SourceDirectory);
        var server = Enumerate(serverPaks).Where(file =>
        {
            var name = Path.GetFileName(file);
            return states.ContainsKey(LoosePakMods.Scan([name]).Single().BaseName)
                || manifest.Files.ContainsKey(name);
        });
        var stagedByName = Index(staged);
        var serverByName = Index(server);

        foreach (var (name, hash) in manifest.Files.ToArray())
        {
            ValidateName(name);
            var path = Path.Combine(serverPaks, name);
            if (hash is null)
            {
                if (File.Exists(path) || Directory.Exists(path))
                    throw new InvalidDataException($"An interrupted server Pak deployment needs review: {path}");
                manifest.Files.Remove(name);
                SaveManifest(manifest);
                continue;
            }
            if (File.Exists(path) && !string.Equals(Hash(path), hash, StringComparison.Ordinal))
                throw new IOException($"The launcher-owned server Pak was changed and cannot be replaced or removed: {path}");
            if (File.Exists(path) && !stagedByName.ContainsKey(name))
                throw new IOException($"The staged original is missing; the server Pak was preserved: {path}");
        }

        var migrations = new List<(string Source, string Name)>();
        foreach (var (name, source) in serverByName)
        {
            if (!states.ContainsKey(BaseName(name)))
                continue;
            if (manifest.Files.ContainsKey(name))
            {
                if (!Path.GetFileName(source).Equals(name, StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"An unexpected disabled server Pak conflicts with the deployment: {source}");
                continue;
            }
            if (stagedByName.ContainsKey(name))
                throw new IOException($"A server Pak conflicts with the staged copy: {source}");
            migrations.Add((source, name));
        }

        foreach (var (source, name) in migrations)
        {
            _ = Hash(source);
            Directory.CreateDirectory(SourceDirectory);
            File.Move(source, Path.Combine(SourceDirectory, name));
            stagedByName.Add(name, Path.Combine(SourceDirectory, name));
        }

        var desired = stagedByName
            .Where(item => states.TryGetValue(BaseName(item.Key), out var enabled) && enabled)
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, hash) in manifest.Files.ToArray())
        {
            var destination = Path.Combine(serverPaks, name);
            var keep = desired.TryGetValue(name, out var source)
                && string.Equals(hash, Hash(source), StringComparison.Ordinal);
            if (keep && File.Exists(destination))
                continue;
            if (File.Exists(destination))
                File.Delete(destination);
            manifest.Files.Remove(name);
            SaveManifest(manifest);
        }

        foreach (var (name, source) in desired)
        {
            var destination = Path.Combine(serverPaks, name);
            if (manifest.Files.ContainsKey(name))
                continue;
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new IOException($"A server Pak already exists and cannot be overwritten: {destination}");
            Directory.CreateDirectory(serverPaks);
            var temporary = Path.Combine(serverPaks, $".launcher-pak-{Guid.NewGuid():N}.tmp");
            try
            {
                _ = Hash(source);
                File.Copy(source, temporary, overwrite: false);
                var hash = Hash(temporary);
                manifest.Files.Add(name, null);
                SaveManifest(manifest);
                File.Move(temporary, destination);
                manifest.Files[name] = hash;
                SaveManifest(manifest);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }

    internal bool RemoveSources(IReadOnlyCollection<string> baseNames)
    {
        using var sync = AcquireLock();
        var manifest = LoadManifest();
        ValidateDirectory(SourceDirectory);
        ValidateDirectory(serverPaks);
        var names = baseNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staged = Index(Enumerate(SourceDirectory))
            .Where(item => names.Contains(BaseName(item.Key))).ToArray();
        var owned = manifest.Files.Where(item => names.Contains(BaseName(item.Key))).ToArray();
        if (staged.Length == 0 && owned.Length == 0)
            return false;

        foreach (var (name, hash) in owned)
        {
            ValidateName(name);
            var destination = Path.Combine(serverPaks, name);
            if (hash is null || (File.Exists(destination)
                && !string.Equals(Hash(destination), hash, StringComparison.Ordinal)))
                throw new IOException($"The server Pak cannot safely be removed: {destination}");
        }
        foreach (var (name, _) in staged)
        {
            var destination = Path.Combine(serverPaks, name);
            if ((File.Exists(destination) && !manifest.Files.ContainsKey(name))
                || File.Exists(destination + LoosePakMods.DisabledSuffix))
                throw new IOException($"An unowned server Pak conflicts with the staged copy: {destination}");
        }
        foreach (var (name, _) in owned)
        {
            var destination = Path.Combine(serverPaks, name);
            if (File.Exists(destination))
                File.Delete(destination);
            manifest.Files.Remove(name);
            SaveManifest(manifest);
        }
        foreach (var (_, source) in staged)
        {
            _ = Hash(source);
            File.Delete(source);
        }
        return true;
    }

    private Manifest LoadManifest()
    {
        if (!File.Exists(ManifestPath))
            return new Manifest();
        Manifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(ManifestPath))
                ?? throw new InvalidDataException("The server Pak manifest is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The server Pak manifest could not be read.", ex);
        }
        if (manifest.Version != 1 || manifest.Files is null)
            throw new InvalidDataException("The server Pak manifest is invalid.");
        manifest.Files = new Dictionary<string, string?>(manifest.Files, StringComparer.OrdinalIgnoreCase);
        return manifest;
    }

    private void SaveManifest(Manifest manifest)
    {
        Directory.CreateDirectory(serverRoot);
        var temporary = ManifestPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(manifest));
        File.Move(temporary, ManifestPath, overwrite: true);
    }

    private static Dictionary<string, string> Index(IEnumerable<string> files)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            ValidateFile(file);
            var name = Path.GetFileName(file);
            if (LoosePakMods.IsDisabled(name))
                name = name[..^LoosePakMods.DisabledSuffix.Length];
            ValidateName(name);
            if (!result.TryAdd(name, file))
                throw new IOException($"Multiple Pak files have the same active name: {name}");
        }
        return result;
    }

    private static IEnumerable<string> Enumerate(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory).Where(LoosePakMods.IsPakFamily).ToArray()
            : [];

    private static string BaseName(string name) =>
        LoosePakMods.Scan([name]).Single().BaseName;

    private static void ValidateName(string name)
    {
        if (name.Length == 0 || name != Path.GetFileName(name) || !LoosePakMods.IsPakFamily(name)
            || LoosePakMods.IsDisabled(name))
            throw new InvalidDataException($"Invalid server Pak filename: {name}");
    }

    private static void ValidateDirectory(string path)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(path)); directory is not null; directory = directory.Parent)
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Linked Pak directories are not supported: {directory.FullName}");
    }

    private static string Hash(string path)
    {
        ValidateFile(path);
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void ValidateFile(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Linked Pak files are not supported: {path}");
    }

    private IDisposable AcquireLock()
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(serverRoot).ToUpperInvariant())));
        var mutex = new Mutex(false, @"Global\PalworldLauncher.ServerPaks." + key);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
        {
            mutex.Dispose();
            throw new IOException("Another launcher is managing these server Paks.");
        }
        return new StoreLock(mutex);
    }

    private sealed class StoreLock(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
