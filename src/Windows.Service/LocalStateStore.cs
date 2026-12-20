using System.Text.Json;
using Microsoft.Extensions.Options;
using PcAccessControl.Shared;

namespace PcAccessControl.WindowsService;

public sealed class LocalPersistedState
{
    public bool UnlimitedMode { get; set; }
    public string? UnlimitedModeByAdminName { get; set; }
    public int RemainingSeconds { get; set; }
    public string TodayDate { get; set; } = string.Empty;
    public int TodayUsedSeconds { get; set; }
    public List<ScheduleRuleDto> CachedRules { get; set; } = new();
}

public sealed class LocalStateStore
{
    private readonly string _filePath;
    private readonly object _sync = new();
    private LocalPersistedState _state = new();

    public LocalStateStore(IOptions<ServiceOptions> options)
    {
        Directory.CreateDirectory(options.Value.DataDirectory);
        _filePath = Path.Combine(options.Value.DataDirectory, "state.json");
        Load();
    }

    public LocalPersistedState Snapshot()
    {
        lock (_sync)
        {
            return new LocalPersistedState
            {
                UnlimitedMode = _state.UnlimitedMode,
                UnlimitedModeByAdminName = _state.UnlimitedModeByAdminName,
                RemainingSeconds = _state.RemainingSeconds,
                TodayDate = _state.TodayDate,
                TodayUsedSeconds = _state.TodayUsedSeconds,
                CachedRules = _state.CachedRules.ToList()
            };
        }
    }

    public void Update(Action<LocalPersistedState> mutator)
    {
        lock (_sync)
        {
            mutator(_state);
            SaveInternal();
        }
    }

    private void Load()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    var json = File.ReadAllText(_filePath);
                    var loaded = JsonSerializer.Deserialize<LocalPersistedState>(json);
                    if (loaded is not null)
                    {
                        _state = loaded;
                    }
                }
            }
            catch
            {
                _state = new LocalPersistedState();
            }
        }
    }

    private void SaveInternal()
    {
        var tmp = _filePath + ".tmp";
        var json = JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(tmp, json);
        File.Move(tmp, _filePath, overwrite: true);
    }
}
