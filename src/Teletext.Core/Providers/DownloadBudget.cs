using System.Text.Json;

namespace Teletext.Core.Providers;

/// <summary>
/// Downloads left today on a provider with a daily limit. OpenSubtitles reports what is left and
/// when it resets after each download; until it has, Teletext counts its own downloads against
/// the limit for the UTC day.
/// </summary>
public sealed class DownloadBudget
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _gate = new();
    private State _state;

    public DownloadBudget(string path, int dailyLimit)
    {
        _path = path;
        DailyLimit = dailyLimit;
        _state = Load(path);
    }

    /// <summary>20 on a free OpenSubtitles account, 1,000 on VIP.</summary>
    public int DailyLimit { get; }

    public int Remaining(DateTime nowUtc)
    {
        lock (_gate)
        {
            Roll(nowUtc);
            return Math.Max(0, _state.ServerRemaining ?? DailyLimit - _state.Used);
        }
    }

    /// <summary>When the count goes back to the limit: the provider's reset time, else the next UTC midnight.</summary>
    public DateTime ResetsAt(DateTime nowUtc)
    {
        lock (_gate)
        {
            Roll(nowUtc);
            return _state.ResetUtc ?? nowUtc.Date.AddDays(1);
        }
    }

    public void Spent(DownloadResult result, DateTime nowUtc)
    {
        lock (_gate)
        {
            Roll(nowUtc);
            _state = _state with
            {
                Used = _state.Used + 1,
                ServerRemaining = result.Remaining ?? (_state.ServerRemaining is { } r ? r - 1 : null),
                ResetUtc = result.ResetUtc ?? _state.ResetUtc,
            };
            Save();
        }
    }

    /// <summary>The provider said the allowance is spent, whatever Teletext's own count says.</summary>
    public void Exhausted(DateTime? resetUtc, DateTime nowUtc)
    {
        lock (_gate)
        {
            Roll(nowUtc);
            _state = _state with { ServerRemaining = 0, ResetUtc = resetUtc ?? _state.ResetUtc ?? nowUtc.Date.AddDays(1) };
            Save();
        }
    }

    // A new day, or a reset time that has passed, starts the count again.
    private void Roll(DateTime nowUtc)
    {
        var expired = _state.ResetUtc is { } reset ? nowUtc >= reset : nowUtc.Date > _state.DayUtc;
        if (expired)
        {
            _state = new State(nowUtc.Date, 0, null, null);
            Save();
        }
    }

    private static State Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path), Options) ?? State.Fresh : State.Fresh;
        }
        catch (JsonException)
        {
            return State.Fresh;
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_state, Options));
        File.Move(temp, _path, overwrite: true);
    }

    private sealed record State(DateTime DayUtc, int Used, int? ServerRemaining, DateTime? ResetUtc)
    {
        public static State Fresh => new(DateTime.MinValue, 0, null, null);
    }
}
