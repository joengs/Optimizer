using System.Text.Json;
using Optimizer.Core.Models;

namespace Optimizer.Core;

public sealed class SessionHistoryStore
{
    private const int MaxSessions = 40;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;

    public SessionHistoryStore(string? path = null)
    {
        _path = path ?? AppPaths.HistoryPath;
    }

    public IReadOnlyList<SuspendedSessionRecord> Load()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<SuspendedSessionRecord>>(File.ReadAllText(_path), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void Upsert(SuspendedSessionRecord session)
    {
        var sessions = Load().Where(item => item.Id != session.Id).ToList();
        sessions.Insert(0, session);
        if (sessions.Count > MaxSessions)
        {
            sessions = sessions.Take(MaxSessions).ToList();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(sessions, JsonOptions));
        File.Copy(temp, _path, overwrite: true);
        File.Delete(temp);
    }

    public void SaveFromSnapshot(BoostSnapshot snapshot, DateTime? endedUtc = null)
    {
        if (snapshot.SessionId == Guid.Empty)
        {
            snapshot.SessionId = Guid.NewGuid();
        }

        Upsert(new SuspendedSessionRecord
        {
            Id = snapshot.SessionId,
            StartedUtc = snapshot.CreatedUtc,
            EndedUtc = endedUtc,
            GameName = snapshot.ActiveGameName,
            Suspended = snapshot.Suspended
                .Select(record =>
                {
                    var copy = new SuspendedProcessRecord
                    {
                        Id = record.Id,
                        Name = record.Name,
                        Path = record.Path,
                        Description = record.Description,
                        Company = record.Company,
                        Product = record.Product,
                        StartTimeUtc = record.StartTimeUtc
                    };
                    ProcessIdentity.Enrich(copy);
                    return copy;
                })
                .OrderBy(record => record.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(record => record.Id)
                .ToList()
        });
    }
}
