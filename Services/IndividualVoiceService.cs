using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using Serilog;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.Settings;

namespace TtsStreamSupporter.Services;

public class IndividualVoiceService
{
    private readonly Random _random = new();

    private readonly Dictionary<string, string> _assignments;
    private readonly Dictionary<string, string> _nttsAssignments;

    // Список доступных NTTS-спикеров (id, например "papich"), загружается из файла
    private readonly List<string> _nttsVoiceNames = new();
    private readonly NttsSpeakerLookupService _nttsSpeakerLookupService;
    private readonly SettingsService? _settings;

    public ObservableCollection<IndividualVoiceSettings> Voices { get; }
        = new();

    public ObservableCollection<IndividualVoiceSettings> NttsVoicesSettings { get; }
        = new();

    public ObservableCollection<IndividualVoiceAssignment> Assignments { get; }
        = new();

    // Отдельная коллекция привязок именно для NTTS-голосов
    public ObservableCollection<IndividualVoiceAssignment> NttsAssignments { get; }
        = new();

    public event Action? VoicesCatalogChanged;
    public event Action<string>? SingleVoiceChanged;

    public IndividualVoiceService(
        NttsSpeakerLookupService nttsSpeakerLookupService,
        SettingsService? settings = null)
    {
        _nttsSpeakerLookupService = nttsSpeakerLookupService;
        _settings = settings;

        var savedAssignments = IndividualVoiceAssignmentStorage.Load();
        _assignments = savedAssignments
            .GroupBy(x => CreateUserKey(x.Username, x.Platform))
            .ToDictionary(g => g.Key, g => g.Last().VoiceName);

        foreach (var assignment in savedAssignments)
            Assignments.Add(assignment);

        // --- NTTS ---
        LoadNttsVoices();

        var savedNttsAssignments = NttsVoiceAssignmentStorage.Load();
        _nttsAssignments = savedNttsAssignments
            .GroupBy(x => CreateUserKey(x.Username, x.Platform))
            .ToDictionary(g => g.Key, g => g.Last().VoiceName);

        foreach (var assignment in savedNttsAssignments)
            NttsAssignments.Add(assignment);

        ThemePalette.ThemeChanged += () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var v in Voices)
                    v.RefreshTheme();
                foreach (var v in NttsVoicesSettings)
                    v.RefreshTheme();
            });
        };
    }

    // ============================================
    // ГОЛОСА
    // ============================================

    public void AddVoice(
        IndividualVoiceSettings voice)
    {
        voice.PropertyChanged += OnVoiceSettingsChanged;

        Voices.Add(voice);
        VoicesCatalogChanged?.Invoke();
    }

    private void OnVoiceSettingsChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        VoiceSettingsStorage.Save(Voices.Concat(NttsVoicesSettings));
    }

    private void SyncNttsVoicesSettings()
    {
        var saved = VoiceSettingsStorage.Load();

        void ApplySync()
        {
            foreach (var old in NttsVoicesSettings)
                old.PropertyChanged -= OnVoiceSettingsChanged;

            NttsVoicesSettings.Clear();

            foreach (var speakerId in _nttsVoiceNames.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var settings = saved.TryGetValue(speakerId, out var dto)
                    ? new IndividualVoiceSettings(speakerId, dto.Volume, dto.Speed, dto.IsEnabled, "NTTS")
                    : new IndividualVoiceSettings(speakerId, 100, 0, true, "NTTS");

                settings.PropertyChanged += OnVoiceSettingsChanged;
                NttsVoicesSettings.Add(settings);
            }

            VoicesCatalogChanged?.Invoke();
        }

        if (Dispatcher.UIThread.CheckAccess())
            ApplySync();
        else
            Dispatcher.UIThread.Post(ApplySync);
    }

    public IndividualVoiceSettings? GetNttsVoiceSettings(string speakerId)
    {
        if (string.IsNullOrWhiteSpace(speakerId))
            return null;

        return NttsVoicesSettings.FirstOrDefault(
            v => string.Equals(v.Name, speakerId, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsNttsVoiceEnabled(string voiceName)
    {
        var settings = GetNttsVoiceSettings(voiceName);
        return settings == null || settings.IsEnabled;
    }

    private List<string> GetEnabledNttsVoiceNames()
    {
        return _nttsVoiceNames.Where(IsNttsVoiceEnabled).ToList();
    }

    // ============================================
    // ЗАГРУЗКА NTTS-ГОЛОСОВ ИЗ ФАЙЛА
    // ============================================
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };
    private static DateTime _lastNttsDownloadAttemptUtc = DateTime.MinValue;
    private static readonly TimeSpan NttsDownloadCooldown = TimeSpan.FromMinutes(2);

    public static string GetNttsVoicesFilePath()
    {
        return DirectoryService.NttsVoicesFilePath;
    }

    private void LoadNttsVoices()
    {
        _nttsVoiceNames.Clear();

        string? filePath = null;
        if (File.Exists(DirectoryService.NttsVoicesFilePath))
        {
            filePath = DirectoryService.NttsVoicesFilePath;
        }
        else if (File.Exists(DirectoryService.NttsVoicesDataForProgramFilePath))
        {
            filePath = DirectoryService.NttsVoicesDataForProgramFilePath;
        }
        else
        {
            string legacyAppDataUi = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TtsStreamSupporter",
                "DataForProgram",
                "NttsVoices.json");
            string legacyBase = Path.Combine(AppContext.BaseDirectory, "DataForProgram", "NttsVoices.json");

            if (File.Exists(legacyAppDataUi))
                filePath = legacyAppDataUi;
            else if (File.Exists(legacyBase))
                filePath = legacyBase;
        }

        if (filePath == null || !File.Exists(filePath))
            return;

        try
        {
            string json = File.ReadAllText(filePath);

            var data = JsonSerializer.Deserialize<NttsVoicesFile>(
                json,
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

            if (data == null)
                return;

            var allEntries =
                data.Voices.Concat(data.CustomVoices);

            foreach (var entry in allEntries)
            {
                var speakerId = entry.Speakers.FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(speakerId))
                    _nttsVoiceNames.Add(speakerId);
            }

            try
            {
                if (!File.Exists(DirectoryService.NttsVoicesFilePath))
                    File.WriteAllText(DirectoryService.NttsVoicesFilePath, json);
                if (!File.Exists(DirectoryService.NttsVoicesDataForProgramFilePath))
                    File.WriteAllText(DirectoryService.NttsVoicesDataForProgramFilePath, json);
            }
            catch { }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Не удалось загрузить локальный NttsVoices.json");
            _nttsVoiceNames.Clear();
        }

        SyncNttsVoicesSettings();
    }

    private async Task<bool> DownloadNttsVoicesAsync()
    {
        const string url =
            "https://nttsfuckrkn.fdev.team/api/v1/tts/speakers";

        try
        {
            Log.Information("Загрузка списка NTTS-голосов с сервера");

            string json =
                await _httpClient.GetStringAsync(url);

            var data = JsonSerializer.Deserialize<NttsVoicesFile>(
                json,
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

            if (data == null)
            {
                Log.Warning("Сервер вернул некорректный список NTTS-голосов");
                return false;
            }

            string filePath = DirectoryService.NttsVoicesFilePath;
            string dfpPath = DirectoryService.NttsVoicesDataForProgramFilePath;

            string? directory = Path.GetDirectoryName(filePath);
            if (directory != null && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            string? dfpDir = Path.GetDirectoryName(dfpPath);
            if (dfpDir != null && !Directory.Exists(dfpDir))
                Directory.CreateDirectory(dfpDir);

            await File.WriteAllTextAsync(filePath, json);
            try
            {
                await File.WriteAllTextAsync(dfpPath, json);
            }
            catch { }

            _nttsVoiceNames.Clear();

            var allEntries =
                data.Voices.Concat(data.CustomVoices);

            foreach (var entry in allEntries)
            {
                var speakerId = entry.Speakers.FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(speakerId))
                    _nttsVoiceNames.Add(speakerId);
            }

            Log.Information(
                "Загружено {Count} NTTS-голосов",
                _nttsVoiceNames.Count);

            SyncNttsVoicesSettings();
            return _nttsVoiceNames.Count > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(
                ex,
                "Не удалось загрузить список NTTS-голосов с сервера");

            return false;
        }
    }

    /// <summary>
    /// Перечитать NttsVoices.json заново (например, после обновления файла кнопкой в UI).
    /// </summary>
    public void ReloadNttsVoices()
    {
        LoadNttsVoices();
    }

    // ============================================
    // ПОЛУЧЕНИЕ ГОЛОСА (обычные)
    // ============================================ public async Task<string?> GetNttsVoiceForUserAsync(

    private bool IsLocalEngineAllowed(IndividualVoiceSettings voice)
    {
        bool useSapi = _settings?.Settings.UseSapiEngine ?? true;
        bool usePiper = _settings?.Settings.UsePiperEngine ?? true;

        return voice.Engine switch
        {
            "Piper" => usePiper,
            _ => useSapi
        };
    }

    public string? GetSingleVoiceRespectingEngine(string? preferredVoiceName)
    {
        bool useSapi = _settings?.Settings.UseSapiEngine ?? true;
        bool usePiper = _settings?.Settings.UsePiperEngine ?? true;

        if (!useSapi && !usePiper)
            return null;

        if (!string.IsNullOrWhiteSpace(preferredVoiceName))
        {
            var preferred = Voices.FirstOrDefault(
                v => string.Equals(v.Name, preferredVoiceName, StringComparison.OrdinalIgnoreCase));

            if (preferred == null || IsLocalEngineAllowed(preferred))
                return preferredVoiceName;
        }

        return Voices.FirstOrDefault(v => v.IsEnabled && IsLocalEngineAllowed(v))?.Name
            ?? Voices.FirstOrDefault(IsLocalEngineAllowed)?.Name;
    }

    public IndividualVoiceSettings? GetVoiceForUser(string username, string platform)
    {
        string userKey = CreateUserKey(username, platform);

        if (_assignments.TryGetValue(userKey, out string? voiceName))
        {
            var existingVoice = Voices.FirstOrDefault(x => x.Name == voiceName);
            if (existingVoice != null && existingVoice.IsEnabled && IsLocalEngineAllowed(existingVoice))
                return existingVoice;

            _assignments.Remove(userKey);

            var oldAssignment = FindAssignment(Assignments, username, platform);
            if (oldAssignment != null)
                Assignments.Remove(oldAssignment);

            SaveAssignments();
        }

        var enabledVoices = Voices.Where(x => x.IsEnabled && IsLocalEngineAllowed(x)).ToList();
        if (enabledVoices.Count == 0)
            return null;

        var selectedVoice = enabledVoices[_random.Next(enabledVoices.Count)];
        _assignments[userKey] = selectedVoice.Name;

        var assignment = new IndividualVoiceAssignment
        {
            Username = username,
            Platform = platform,
            VoiceName = selectedVoice.Name
        };

        Assignments.Add(assignment);
        SaveAssignments();

        return selectedVoice;
    }

    /// <summary>
    /// Выбирает голос пользователя с учётом всех включённых движков (SAPI, Piper, NTTS).
    /// </summary>
    public async Task<(string? NttsSpeaker, IndividualVoiceSettings? LocalVoice)> ResolveVoiceAcrossEnginesAsync(
        string username,
        string platform,
        string message)
    {
        bool useNtts = _settings?.Settings.CheckBoxNttsVoicesIsEnabled ?? false;
        bool useSapi = _settings?.Settings.UseSapiEngine ?? true;
        bool usePiper = _settings?.Settings.UsePiperEngine ?? true;
        bool useLocal = useSapi || usePiper;

        if (!useNtts && !useLocal)
            return (null, null);

        if (useNtts && !useLocal)
        {
            string? speaker = await GetNttsVoiceForUserAsync(username, platform, message);
            return (speaker, null);
        }

        if (!useNtts && useLocal)
        {
            var local = GetVoiceForUser(username, platform);
            return (null, local);
        }

        // Смешанный режим: включён и NTTS, и хотя бы один локальный движок (SAPI/Piper)
        string userKey = CreateUserKey(username, platform);

        // 1. Проверяем, есть ли уже сохранённая локальная привязка с разрешённым движком
        if (_assignments.TryGetValue(userKey, out string? localName))
        {
            var existingLocal = Voices.FirstOrDefault(
                x => x.Name == localName && x.IsEnabled && IsLocalEngineAllowed(x));
            if (existingLocal != null)
                return (null, existingLocal);
        }

        // 2. Проверяем, есть ли уже сохранённая NTTS-привязка
        if (_nttsAssignments.TryGetValue(userKey, out string? nttsName) &&
            _nttsVoiceNames.Contains(nttsName) &&
            IsNttsVoiceEnabled(nttsName))
        {
            return (nttsName, null);
        }

        // 3. Случайный выбор из объединённого пула всех включённых движков
        var enabledLocals = Voices.Where(x => x.IsEnabled && IsLocalEngineAllowed(x)).ToList();
        var enabledNtts = GetEnabledNttsVoiceNames();

        int totalCount = enabledLocals.Count + enabledNtts.Count;
        if (totalCount == 0)
            return (null, null);

        int pick = _random.Next(totalCount);
        if (pick < enabledLocals.Count)
        {
            var chosenLocal = enabledLocals[pick];
            SetVoiceForUser(username, platform, chosenLocal.Name);
            return (null, chosenLocal);
        }

        string chosenNtts = enabledNtts[pick - enabledLocals.Count];
        SetNttsVoiceForUser(username, platform, chosenNtts);
        return (chosenNtts, null);
    }

    // ============================================
    // ПОЛУЧЕНИЕ ГОЛОСА (NTTS)
    // ============================================

    /// <summary>
    /// Возвращает speaker id (например "papich") для NTTS-синтеза.
    /// Если сообщение начинается с команды смены голоса (например "[команда] <голос>") — меняет привязку пользователя
    /// и возвращает null (это команда, а не текст для озвучки).
    /// Если у пользователя ещё нет привязки — выбирает случайный голос
    /// из NttsVoices.json и сохраняет привязку.
    /// </summary>
    public async Task<string?> GetNttsVoiceForUserAsync(
        string username,
        string platform,
        string message)
    {
        string userKey =
            CreateUserKey(username, platform);

        // Команда смены голоса обрабатывается ДО проверки существующей привязки,
        // чтобы работать и для пользователей, у которых ещё нет назначенного голоса.
        //попытка скачать голоса, если файлика с ними нет
        if (_nttsVoiceNames.Count == 0)
        {
            if (DateTime.UtcNow - _lastNttsDownloadAttemptUtc < NttsDownloadCooldown)
            {
                return null;
            }

            _lastNttsDownloadAttemptUtc = DateTime.UtcNow;
            Log.Warning("Локальный список NTTS-голосов пуст. Пробуем загрузить его с сервера.");

            bool loaded = await DownloadNttsVoicesAsync();

            if (!loaded)
                if (!loaded || _nttsVoiceNames.Count == 0)
                {
                    Log.Error("Не удалось получить список NTTS-голосов");
                    return null;
                }
        }

        string? commandPrefix = _settings?.Settings.NttsVoiceChangeCommand?.Trim();

        string trimmedMessage = message.TrimStart();
        if (!string.IsNullOrWhiteSpace(commandPrefix) &&
            trimmedMessage.StartsWith(commandPrefix, StringComparison.OrdinalIgnoreCase) &&
            (trimmedMessage.Length == commandPrefix.Length || char.IsWhiteSpace(trimmedMessage[commandPrefix.Length])))
        {
            string query = NormalizeCommandQuery(trimmedMessage[commandPrefix.Length..]);

            if (!string.IsNullOrWhiteSpace(query))
            {
                string? speakerId =
                    await _nttsSpeakerLookupService.FindSpeakerIdAsync(query);

                if (speakerId != null)
                {
                    SetNttsVoiceForUser(
                        username,
                        platform,
                        speakerId);

                    Log.Information(
                        "Голос пользователя {User} на {Platform} изменён на {Voice}",
                        username,
                        platform,
                        speakerId);
                }
                else
                {
                    Log.Information(
                        "Команда {Command}: голос '{Query}' не найден (пользователь {User})",
                        commandPrefix,
                        query,
                        username);
                }
            }

            return null; // это была команда, не озвучиваем текст как обычное сообщение
        }

        // Уже есть привязка — проверяем, что голос всё ещё существует в каталоге и включён
        if (_nttsAssignments.TryGetValue(userKey, out string? voiceName))
        {
            if (_nttsVoiceNames.Contains(voiceName) && IsNttsVoiceEnabled(voiceName))
                return voiceName;

            // Голос пропал из каталога или был отключён
            _nttsAssignments.Remove(userKey);

            var oldAssignment = FindAssignment(NttsAssignments, username, platform);
            if (oldAssignment != null)
                NttsAssignments.Remove(oldAssignment);

            SaveNttsAssignments();
        }

        // Проверяем, есть ли уже связка платформа + ник в NttsAssignments
        var existingAssignment = FindAssignment(NttsAssignments, username, platform);

        // Если в памяти нет, проверяем напрямую в файле с привязками
        if (existingAssignment == null)
        {
            var saved = NttsVoiceAssignmentStorage.Load();
            var fromFile = FindAssignment(saved, username, platform);
            if (fromFile != null)
            {
                existingAssignment = fromFile;
                NttsAssignments.Add(existingAssignment);
            }
        }

        var enabledNttsVoices = GetEnabledNttsVoiceNames();

        // Если связка платформа + ник уже есть — дубликат не создаём!
        if (existingAssignment != null)
        {
            if (_nttsVoiceNames.Contains(existingAssignment.VoiceName) && IsNttsVoiceEnabled(existingAssignment.VoiceName))
            {
                _nttsAssignments[userKey] = existingAssignment.VoiceName;
                return existingAssignment.VoiceName;
            }

            if (enabledNttsVoices.Count == 0)
                return null;

            var newVoice = enabledNttsVoices[_random.Next(enabledNttsVoices.Count)];
            existingAssignment.VoiceName = newVoice;
            _nttsAssignments[userKey] = newVoice;
            SaveNttsAssignments();
            return newVoice;
        }

        if (enabledNttsVoices.Count == 0)
            return null;

        var selectedVoiceName = enabledNttsVoices[_random.Next(enabledNttsVoices.Count)];
        _nttsAssignments[userKey] = selectedVoiceName;

        NttsAssignments.Add(new IndividualVoiceAssignment
        {
            Username = username,
            Platform = platform,
            VoiceName = selectedVoiceName
        });

        SaveNttsAssignments();
        return selectedVoiceName;
    }

    // ============================================
    // ИЗМЕНЕНИЕ ГОЛОСА (обычные)
    // ============================================

    public bool IsNttsAssignment(IndividualVoiceAssignment assignment) =>
        NttsAssignments.Contains(assignment);

    public void AssignVoiceAnyEngine(IndividualVoiceAssignment assignment, IndividualVoiceSettings chosenVoice)
    {
        if (assignment == null || chosenVoice == null || string.IsNullOrWhiteSpace(chosenVoice.Name))
            return;

        string userKey = CreateUserKey(assignment.Username, assignment.Platform);
        bool targetIsNtts = string.Equals(chosenVoice.Engine, "NTTS", StringComparison.OrdinalIgnoreCase);

        if (targetIsNtts)
        {
            // Удаляем старую локальную привязку, если пользователь переходит с SAPI/Piper на NTTS
            if (Assignments.Contains(assignment))
            {
                Assignments.Remove(assignment);
                _assignments.Remove(userKey);
                SaveAssignments();
            }
            else
            {
                var oldLocal = FindAssignment(Assignments, assignment.Username, assignment.Platform);
                if (oldLocal != null)
                {
                    Assignments.Remove(oldLocal);
                    _assignments.Remove(userKey);
                    SaveAssignments();
                }
            }

            SetNttsVoiceForUser(assignment.Username, assignment.Platform, chosenVoice.Name);
        }
        else
        {
            // Удаляем старую NTTS-привязку, если пользователь переходит с NTTS на SAPI/Piper
            if (NttsAssignments.Contains(assignment))
            {
                NttsAssignments.Remove(assignment);
                _nttsAssignments.Remove(userKey);
                SaveNttsAssignments();
            }
            else
            {
                var oldNtts = FindAssignment(NttsAssignments, assignment.Username, assignment.Platform);
                if (oldNtts != null)
                {
                    NttsAssignments.Remove(oldNtts);
                    _nttsAssignments.Remove(userKey);
                    SaveNttsAssignments();
                }
            }

            SetVoiceForUser(assignment.Username, assignment.Platform, chosenVoice.Name);
        }
    }

    public void ChangeAssignmentVoice(IndividualVoiceAssignment assignment, string voiceName)
    {
        if (assignment == null || string.IsNullOrWhiteSpace(voiceName))
            return;

        var voice = Voices.FirstOrDefault(x => x.Name == voiceName);
        if (voice == null || !voice.IsEnabled)
            return;

        string userKey = CreateUserKey(assignment.Username, assignment.Platform);
        _assignments[userKey] = voiceName;
        assignment.VoiceName = voiceName;

        SaveAssignments();
    }

    // ============================================
    // ИЗМЕНЕНИЕ ГОЛОСА (NTTS)
    // ============================================

    public void ChangeNttsAssignmentVoice(IndividualVoiceAssignment assignment, string voiceName)
    {
        if (assignment == null || string.IsNullOrWhiteSpace(voiceName) || !_nttsVoiceNames.Contains(voiceName))
            return;

        string userKey = CreateUserKey(assignment.Username, assignment.Platform);
        _nttsAssignments[userKey] = voiceName;
        assignment.VoiceName = voiceName;

        SaveNttsAssignments();
    }

    // ============================================
    // СОХРАНЕНИЕ
    // ============================================

    private void SaveAssignments()
    {
        IndividualVoiceAssignmentStorage.Save(Assignments);
    }

    private void SaveNttsAssignments()
    {
        var distinctAssignments = NttsAssignments
            .GroupBy(x => CreateUserKey(x.Username, x.Platform), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();

        NttsVoiceAssignmentStorage.Save(distinctAssignments);
    }

    public void ClearAssignments()
    {
        _assignments.Clear();
        Assignments.Clear();
        SaveAssignments();
    }

    public void ClearNttsAssignments()
    {
        _nttsAssignments.Clear();
        NttsAssignments.Clear();
        SaveNttsAssignments();
    }

    // ============================================
    // КЛЮЧ
    // ============================================

    private static string CreateUserKey(
        string? username,
        string? platform)
    {
        var p = string.IsNullOrWhiteSpace(platform) ? "unknown" : platform.Trim().ToLowerInvariant();
        var u = string.IsNullOrWhiteSpace(username) ? "anonymous" : username.Trim().ToLowerInvariant();
        return $"{p}:{u}";
    }

    /// <summary>
    /// Принудительно устанавливает NTTS-голос пользователю (например, по команде !s).
    /// Создаёт привязку, если её ещё не было, или обновляет существующую.
    /// </summary>
    public void SetNttsVoiceForUser(
        string username,
        string platform,
        string speakerId)
    {
        string userKey = CreateUserKey(username, platform);

        _nttsAssignments[userKey] = speakerId;

        // Если голос пришёл из живого API и его ещё нет в локальном каталоге —
        // добавляем, чтобы GetNttsVoiceForUserAsync() не сбросил привязку при следующем обращении.
        if (!_nttsVoiceNames.Contains(speakerId))
        {
            _nttsVoiceNames.Add(speakerId);
        }

        var existing = FindAssignment(NttsAssignments, username, platform);
        if (existing != null)
        {
            existing.VoiceName = speakerId;
        }
        else
        {
            NttsAssignments.Add(new IndividualVoiceAssignment
            {
                Username = username,
                Platform = platform,
                VoiceName = speakerId
            });
        }

        SaveNttsAssignments();
    }

    /// <summary>
    /// Принудительно устанавливает локальный голос (SAPI/Piper) пользователю.
    /// </summary>
    public void SetVoiceForUser(
        string username,
        string platform,
        string voiceName)
    {
        string userKey = CreateUserKey(username, platform);
        _assignments[userKey] = voiceName;

        void UpdateCollection()
        {
            var existing = FindAssignment(Assignments, username, platform);
            if (existing != null)
            {
                existing.VoiceName = voiceName;
            }
            else
            {
                Assignments.Add(new IndividualVoiceAssignment
                {
                    Username = username,
                    Platform = platform,
                    VoiceName = voiceName
                });
            }

            SaveAssignments();
        }

        if (Dispatcher.UIThread.CheckAccess())
            UpdateCollection();
        else
            Dispatcher.UIThread.Post(UpdateCollection);
    }

    /// <summary>
    /// Переключает голос по пользовательской команде из чата (ищет среди NTTS при включённом NTTS и среди локальных голосов).
    /// </summary>
    public async Task<bool> TrySwitchVoiceByCommandAsync(
        string username,
        string platform,
        string query,
        bool isNttsEnabled)
    {
        if (string.IsNullOrWhiteSpace(query))
            return false;

        string trimmedQuery = NormalizeCommandQuery(query);
        if (string.IsNullOrWhiteSpace(trimmedQuery))
            return false;

        // 1. Если включён NTTS, сначала ищем среди включённых NTTS-спикеров
        if (isNttsEnabled)
        {
            string? speakerId = await _nttsSpeakerLookupService.FindSpeakerIdAsync(trimmedQuery);
            if (speakerId == null && _nttsVoiceNames.Count > 0)
            {
                speakerId = _nttsVoiceNames.FirstOrDefault(
                    s => IsNttsVoiceEnabled(s) && s.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase));
            }

            if (speakerId != null && IsNttsVoiceEnabled(speakerId))
            {
                SetNttsVoiceForUser(username, platform, speakerId);
                Log.Information(
                    "Голос NTTS пользователя {User} на {Platform} изменён на {Voice}",
                    username,
                    platform,
                    speakerId);
                return true;
            }
        }

        // 2. Ищем среди включённых локальных голосов (SAPI / Piper) разрешённых движков
        var localVoice = Voices.FirstOrDefault(
                v => v.IsEnabled && IsLocalEngineAllowed(v) && string.Equals(NormalizeCommandQuery(v.Name), trimmedQuery, StringComparison.OrdinalIgnoreCase))
            ?? Voices.FirstOrDefault(
                v => v.IsEnabled && IsLocalEngineAllowed(v) && NormalizeCommandQuery(v.Name).Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase));

        if (localVoice != null)
        {
            if (_settings?.Settings.IndividualVoicesEnabled == true)
            {
                SetVoiceForUser(username, platform, localVoice.Name);
                Log.Information(
                    "Голос пользователя {User} на {Platform} изменён на {Voice}",
                    username,
                    platform,
                    localVoice.Name);
            }
            else if (_settings != null)
            {
                _settings.Settings.SelectedSingleVoice = localVoice.Name;
                _ = _settings.DelayedSave();
                SingleVoiceChanged?.Invoke(localVoice.Name);
                Log.Information(
                    "Активный голос озвучки изменён на {Voice} (по команде от {User})",
                    localVoice.Name,
                    username);
            }

            return true;
        }

        Log.Information(
            "Команда смены голоса: голос '{Query}' не найден (пользователь {User})",
            trimmedQuery,
            username);
        return false;
    }

    private static string NormalizeCommandQuery(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        return string.Join(
            ' ',
            input.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool Matches(IndividualVoiceAssignment item, string username, string platform) =>
        string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(item.Platform, platform, StringComparison.OrdinalIgnoreCase);

    private static IndividualVoiceAssignment? FindAssignment(IEnumerable<IndividualVoiceAssignment> source, string username, string platform) =>
        source.FirstOrDefault(x => Matches(x, username, platform));
}