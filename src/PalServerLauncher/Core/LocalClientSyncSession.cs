using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace PalServerLauncher.Core;

internal enum ClientSyncNoticeReason { AlreadyExists, Added, Changed, Unverified, Error }

internal sealed record ClientSyncNotice(string Path, ClientSyncNoticeReason Reason);

/// <summary>Persists the files owned by one temporary local-client sync.</summary>
internal sealed class LocalClientSyncSession
{
    private sealed class Manifest
    {
        public int Version { get; set; }
        public string OwnerServerRoot { get; set; } = "";
        public Dictionary<string, string?> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> CreatedDirectories { get; set; } = [];
        public Dictionary<string, List<string>> Baselines { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Conflicts { get; set; } = [];
    }

    private readonly string _root;
    private readonly string _manifestPath;
    private readonly Manifest _manifest;
    internal IReadOnlyList<ClientSyncNotice> Conflicts =>
        _manifest.Conflicts.Select(path => new ClientSyncNotice(path, ClientSyncNoticeReason.AlreadyExists)).ToArray();

    private LocalClientSyncSession(string root, string manifestPath, Manifest manifest)
    {
        _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        _manifestPath = manifestPath;
        _manifest = manifest;
    }

    internal static IDisposable AcquireLock(string pakDirectory)
    {
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pakDirectory.ToUpperInvariant())));
        var mutex = new Mutex(false, @"Global\PalworldLauncher.ClientSync." + name);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
        {
            mutex.Dispose();
            throw new IOException("Another launcher is currently synchronizing this client.");
        }
        return new ClientLock(mutex);
    }

    private sealed class ClientLock(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    internal static LocalClientSyncSession Start(string root, string pakDirectory, string serverRoot)
    {
        var path = Path.Combine(pakDirectory, ".palworld-launcher-mods.json");
        var session = new LocalClientSyncSession(root, path, new Manifest
        {
            Version = 2, OwnerServerRoot = Path.GetFullPath(serverRoot).TrimEnd(Path.DirectorySeparatorChar),
        });
        session.EnsureDirectory(pakDirectory);
        session.WatchDirectory(pakDirectory);
        session.Save();
        return session;
    }

    internal void WatchDirectory(string directory)
    {
        var key = Relative(directory);
        if (_manifest.Baselines.ContainsKey(key))
            return;
        _manifest.Baselines[key] = Snapshot(directory).Select(Relative).ToList();
        Save();
    }

    internal void Copy(string source, string destination)
    {
        if (IsLogFile(source))
            return;
        var key = Relative(destination);
        EnsureSafePath(destination);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            if (_manifest.Files.TryGetValue(key, out var existingHash)
                && existingHash is not null && File.Exists(destination)
                && string.Equals(existingHash, Hash(destination), StringComparison.Ordinal)
                && string.Equals(existingHash, Hash(source), StringComparison.Ordinal))
                return;
            if (!_manifest.Conflicts.Contains(key, StringComparer.OrdinalIgnoreCase))
                _manifest.Conflicts.Add(key);
            Save();
            return;
        }

        EnsureDirectory(Path.GetDirectoryName(destination)!);
        var hash = Hash(source);
        _manifest.Files[key] = null;
        Save();
        FileOperation($"copy '{source}' to '{destination}'", () => File.Copy(source, destination, overwrite: false));
        _manifest.Files[key] = hash;
        Save();
    }

    /// <summary>Delete a stale launcher-created file left by an older sync layout. The file is removed only when
    /// its contents match one of <paramref name="candidateSources"/>, so user-authored files are never touched.
    /// Returns true when the file was removed.</summary>
    internal bool RemoveStaleCopy(string destination, IEnumerable<string> candidateSources)
    {
        EnsureSafePath(destination);
        if (!File.Exists(destination))
            return false;
        var existing = Hash(destination);
        if (!candidateSources.Any(source => File.Exists(source)
                && string.Equals(Hash(source), existing, StringComparison.Ordinal)))
            return false;
        FileOperation($"delete stale '{destination}'", () => File.Delete(destination));
        var key = Relative(destination);
        _manifest.Files.Remove(key);
        _manifest.Conflicts.RemoveAll(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
        Save();
        return true;
    }

    internal static IReadOnlyList<ClientSyncNotice> Cleanup(string root, string pakDirectory, string serverRoot)
    {
        var path = Path.Combine(pakDirectory, ".palworld-launcher-mods.json");
        var session = new LocalClientSyncSession(root, path, new Manifest());
        session.EnsureSafePath(path);
        if (!File.Exists(path))
            return [];
        var manifest = JsonSerializer.Deserialize<Manifest>(FileOperation($"read '{path}'", () => File.ReadAllText(path)))
            ?? throw new InvalidDataException("The client sync manifest is empty.");
        if (manifest.Version != 2)
            throw new InvalidDataException($"The old client sync manifest cannot safely identify launcher-owned files. No files were removed. Review and remove the old manifest manually: {path}");
        if (!string.Equals(manifest.OwnerServerRoot, Path.GetFullPath(serverRoot).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"This client is synchronized by a different server. Its files were left untouched: {path}");
        if (manifest.Files is null || manifest.Baselines is null || manifest.CreatedDirectories is null
            || manifest.Conflicts is null || manifest.Baselines.Values.Any(value => value is null))
            throw new InvalidDataException("The client sync manifest is incomplete. No files were removed.");
        session = new LocalClientSyncSession(root, path, manifest);
        foreach (var item in manifest.Files.Keys.Where(file => !IsLogFile(file))
                     .Concat(manifest.Baselines.Keys).Concat(manifest.CreatedDirectories))
            session.EnsureSafePath(session.Absolute(item));
        var notices = new Dictionary<string, ClientSyncNoticeReason>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.Conflicts.Where(item =>
                     !IsLogFile(item) || Directory.Exists(session.Absolute(item))))
            notices[item] = ClientSyncNoticeReason.AlreadyExists;
        var owned = manifest.Files.Keys.Where(file => !IsLogFile(file)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (scope, baseline) in manifest.Baselines)
        {
            var old = baseline.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in session.Snapshot(session.Absolute(scope)).Select(session.Relative))
                if (!old.Contains(item) && !owned.Contains(item)
                    && !manifest.CreatedDirectories.Contains(item, StringComparer.OrdinalIgnoreCase)
                    && !string.Equals(item, session.Relative(path), StringComparison.OrdinalIgnoreCase))
                    notices.TryAdd(item, ClientSyncNoticeReason.Added);
        }
        foreach (var (relative, hash) in manifest.Files)
        {
            if (IsLogFile(relative))
                continue;
            var file = session.Absolute(relative);
            session.EnsureSafePath(file);
            if (!File.Exists(file))
                continue;
            if (hash is null || !string.Equals(Hash(file), hash, StringComparison.Ordinal))
            {
                notices[relative] = hash is null ? ClientSyncNoticeReason.Unverified : ClientSyncNoticeReason.Changed;
                continue;
            }
            FileOperation($"delete '{file}'", () => File.Delete(file));
        }

        FileOperation($"delete '{path}'", () => File.Delete(path));
        foreach (var directory in manifest.CreatedDirectories.OrderByDescending(item => item.Length))
        {
            var absolute = session.Absolute(directory);
            session.EnsureSafePath(absolute);
            if (Directory.Exists(absolute) && !FileOperation($"list '{absolute}'",
                    () => Directory.EnumerateFileSystemEntries(absolute).Any()))
                FileOperation($"delete directory '{absolute}'", () => Directory.Delete(absolute));
        }
        return notices.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item => new ClientSyncNotice(item.Key, item.Value)).ToArray();
    }

    private void EnsureDirectory(string directory)
    {
        EnsureSafePath(directory);
        if (Directory.Exists(directory))
            return;
        if (string.Equals(Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar),
                _root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            FileOperation($"create directory '{directory}'", () => Directory.CreateDirectory(directory));
            return;
        }
        var parent = Path.GetDirectoryName(directory);
        if (parent is null)
            throw new InvalidDataException("The client directory has no parent.");
        EnsureDirectory(parent);
        FileOperation($"create directory '{directory}'", () => Directory.CreateDirectory(directory));
        _manifest.CreatedDirectories.Add(Relative(directory));
    }

    private IEnumerable<string> Snapshot(string directory)
    {
        EnsureSafePath(directory);
        if (!Directory.Exists(directory))
            yield break;
        foreach (var entry in FileOperation($"list '{directory}'", () => Directory.GetFileSystemEntries(directory)))
        {
            var attributes = FileOperation($"inspect '{entry}'", () => File.GetAttributes(entry));
            if ((attributes & FileAttributes.Directory) != 0 || !IsLogFile(entry))
                yield return entry;
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory)
                foreach (var child in Snapshot(entry))
                    yield return child;
        }
    }

    private string Relative(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A client sync path is outside the configured client directory.");
        return Path.GetRelativePath(_root, full);
    }

    private string Absolute(string relative)
    {
        if (Path.IsPathRooted(relative))
            throw new InvalidDataException("The client sync manifest contains an absolute path.");
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        Relative(path);
        return path;
    }

    private void EnsureSafePath(string path)
    {
        var full = Path.GetFullPath(path);
        var clientRoot = _root.TrimEnd(Path.DirectorySeparatorChar);
        if (Directory.Exists(clientRoot) && (FileOperation($"inspect '{clientRoot}'", () => File.GetAttributes(clientRoot))
                & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Client sync refuses to follow a link: {clientRoot}");
        if (!string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), _root.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            Relative(full);
        for (var current = full; current.StartsWith(_root, StringComparison.OrdinalIgnoreCase);
             current = Path.GetDirectoryName(current)!)
        {
            if ((File.Exists(current) || Directory.Exists(current))
                && (FileOperation($"inspect '{current}'", () => File.GetAttributes(current)) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Client sync refuses to follow a link: {current}");
        }
    }

    private void Save()
    {
        var temporary = _manifestPath + ".tmp";
        FileOperation($"write '{temporary}'", () => File.WriteAllText(temporary, JsonSerializer.Serialize(_manifest)));
        FileOperation($"move '{temporary}' to '{_manifestPath}'", () => File.Move(temporary, _manifestPath, overwrite: true));
    }

    private static string Hash(string path) => FileOperation($"read '{path}'", () =>
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    });

    internal static void FileOperation(string operation, Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Could not {operation}: {ex.Message}", ex);
        }
    }

    internal static T FileOperation<T>(string operation, Func<T> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Could not {operation}: {ex.Message}", ex);
        }
    }

    private static bool IsLogFile(string path) =>
        Path.GetExtension(path).Equals(".log", StringComparison.OrdinalIgnoreCase);
}
