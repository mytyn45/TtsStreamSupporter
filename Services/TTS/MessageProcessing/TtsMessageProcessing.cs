using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NickBuhro.Translit;
using Serilog;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.ViewModels;

namespace TtsStreamSupporter.Services;

public class TtsMessageProcessing
{
    private readonly SettingsService _settings;
    private readonly IndividualVoiceService _individualVoiceService;
    private readonly MessageQueue _messageQueue;
    private readonly MessagePipelineLogService? _pipelineLogService;

    // Скомпилированные регулярные выражения для максимальной производительности
    private static readonly Regex MultiDotRegex = new(@"\.{2,}", RegexOptions.Compiled);
    private static readonly Regex LinkRegex = new(
        @"\b(?:https?:\/\/)?(?:www\.)?(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?\.)+[a-zA-Z]{2,}(?::\d+)?(?:\/[^\s]*)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EmojiRegex = new(
        @"(?:[\u203C-\u3299\u00A9\u00AE\u2000-\u3300\uF000-\uFFFF]|[\uD800-\uDBFF][\uDC00-\uDFFF])",
        RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public TtsMessageProcessing(
        SettingsService settings,
        MessageQueue messageQueue,
        IndividualVoiceService individualVoiceService,
        MessagePipelineLogService? pipelineLogService = null)
    {
        _settings = settings;
        _messageQueue = messageQueue;
        _individualVoiceService = individualVoiceService;
        _pipelineLogService = pipelineLogService;
    }

    public async Task<TtsProcessResult> ProcessIncomingMessage(
        string username,
        string voiceName,
        string message,
        string platform,
        bool isDirectTwitchIrc = false,
        bool isHighlightedMessage = false,
        string? customRewardId = null)
    {
        // 1. Ранняя проверка на пустое сообщение
        if (string.IsNullOrWhiteSpace(message))
        {
            return TtsProcessResult.Empty();
        }

        // 2. Проверка черного списка
        if (!string.IsNullOrWhiteSpace(username) &&
            _settings.Settings.ListBoxItemSourceBlackList.Contains(username.Trim()))
        {
            return TtsProcessResult.Blacklisted();
        }

        // 3. Команды пропуска сообщений (skip / skip all)
        if (_settings.Settings.CheckBoxAllowSkipMessages)
        {
            string trimmedMessage = message.Trim();
            if (!string.IsNullOrEmpty(_settings.Settings.SkipMessage) &&
                string.Equals(trimmedMessage, _settings.Settings.SkipMessage, StringComparison.OrdinalIgnoreCase))
            {
                _messageQueue.SkipCurrent();
                return TtsProcessResult.Skipped();
            }

            if (!string.IsNullOrEmpty(_settings.Settings.SkipAllMessages) &&
                string.Equals(trimmedMessage, _settings.Settings.SkipAllMessages, StringComparison.OrdinalIgnoreCase))
            {
                _messageQueue.Clear();
                _messageQueue.SkipCurrent();
                return TtsProcessResult.Skipped();
            }
        }

        // 4. Проверка команд и префиксов игнорирования
        bool isCommandMessage = false;

        string? voiceCmd = _settings.Settings.VoiceChangeCommand?.Trim();
        string? nttsCmd = _settings.Settings.NttsVoiceChangeCommand?.Trim();
        string trimmedStart = message.TrimStart();

        bool matchesVoiceCmd = !string.IsNullOrWhiteSpace(voiceCmd) &&
            trimmedStart.StartsWith(voiceCmd, StringComparison.OrdinalIgnoreCase) &&
            (trimmedStart.Length == voiceCmd.Length || char.IsWhiteSpace(trimmedStart[voiceCmd.Length]));

        bool matchesNttsCmd = _settings.Settings.CheckBoxNttsVoicesIsEnabled &&
            !string.IsNullOrWhiteSpace(nttsCmd) &&
            trimmedStart.StartsWith(nttsCmd, StringComparison.OrdinalIgnoreCase) &&
            (trimmedStart.Length == nttsCmd.Length || char.IsWhiteSpace(trimmedStart[nttsCmd.Length]));

        if (matchesVoiceCmd)
        {
            string query = trimmedStart[voiceCmd!.Length..].Trim();
            await _individualVoiceService.TrySwitchVoiceByCommandAsync(
                username,
                platform,
                query,
                _settings.Settings.CheckBoxNttsVoicesIsEnabled);
            return TtsProcessResult.Filtered();
        }

        // Проверяем, задана ли NTTS-команда и начинается ли сообщение с неё (только если NTTS включён)
        if (matchesNttsCmd)
        {
            // Не прерываем выполнение — команда отработает дальше (смена голоса),
            // но помечаем как не требующую синтеза речи самого текста команды.
            isCommandMessage = true;
        }
        else if (!string.IsNullOrEmpty(_settings.Settings.DoNotTtsIfStartWith) &&
                 message.StartsWith(_settings.Settings.DoNotTtsIfStartWith, StringComparison.OrdinalIgnoreCase))
        {
            return TtsProcessResult.Filtered();
        }

        // 5. Фильтрация сообщений Twitch за баллы канала (команды чата выше работают без траты баллов)
        if (!isCommandMessage && !IsTwitchTtsAllowed(isDirectTwitchIrc, isHighlightedMessage, customRewardId))
        {
            return TtsProcessResult.Filtered();
        }

        // ==============================
        // ВЫДАЧА ГОЛОСА С УЧЁТОМ ВЫБРАННЫХ ДВИЖКОВ
        // ==============================

        bool useNtts = _settings.Settings.CheckBoxNttsVoicesIsEnabled;
        bool useSapi = _settings.Settings.UseSapiEngine;
        bool usePiper = _settings.Settings.UsePiperEngine;

        if (!useNtts && !useSapi && !usePiper)
        {
            return TtsProcessResult.Filtered();
        }

        string? nttsSpeaker = null;
        IndividualVoiceSettings? individualVoice = null;
        string? singleVoiceName = null;

        if (_settings.Settings.IndividualVoicesEnabled)
        {
            (nttsSpeaker, individualVoice) = await _individualVoiceService.ResolveVoiceAcrossEnginesAsync(
                username,
                platform,
                message);
        }
        else if (useNtts && !useSapi && !usePiper)
        {
            nttsSpeaker = await _individualVoiceService.GetNttsVoiceForUserAsync(
                username,
                platform,
                message);
        }
        else
        {
            singleVoiceName = _individualVoiceService.GetSingleVoiceRespectingEngine(
                _settings.Settings.SelectedSingleVoice);

            if (singleVoiceName == null && useNtts)
            {
                nttsSpeaker = await _individualVoiceService.GetNttsVoiceForUserAsync(
                    username,
                    platform,
                    message);
            }
        }

        // Если это была служебная команда, смена голоса уже отработала выше.
        // Не тратим ресурсы на обработку текста и не озвучиваем.
        if (isCommandMessage)
        {
            return TtsProcessResult.Filtered();
        }

        // ==============================
        // КОНВЕЙЕР ОБРАБОТКИ ТЕКСТА (ПО ВЫБРАННОМУ ПОРЯДКУ 1..7)
        // ==============================

        string voiceLabel = nttsSpeaker != null
            ? $"NTTS: {nttsSpeaker}"
            : individualVoice != null
                ? individualVoice.Name
                : (singleVoiceName ?? _settings.Settings.SelectedSingleVoice ?? "Стандартный");

        string processedMessage = ExecuteOrderedPipeline(
            rawMessage: message,
            username: username,
            platform: platform,
            voiceLabel: voiceLabel);

        if (string.IsNullOrWhiteSpace(processedMessage))
            return TtsProcessResult.Empty();

        // ==============================
        // СБОРКА РЕЗУЛЬТАТА (озвучка)
        // ==============================

        if (nttsSpeaker != null)
        {
            var nttsSettings = _individualVoiceService.GetNttsVoiceSettings(nttsSpeaker);
            return TtsProcessResult.Success(new ProcessedTtsMessage
            {
                Text = processedMessage,
                VoiceName = nttsSpeaker,
                Engine = TtsEngine.Ntts,
                VoiceVolume = nttsSettings?.Volume ?? 100,
                VoiceSpeed = nttsSettings?.Speed ?? 0,
                Platform = platform
            });
        }

        if (individualVoice != null)
        {
            return TtsProcessResult.Success(new ProcessedTtsMessage
            {
                Text = processedMessage,
                VoiceName = individualVoice.Name,
                Engine = TtsEngine.Auto,
                VoiceVolume = individualVoice.Volume,
                VoiceSpeed = individualVoice.Speed,
                Platform = platform
            });
        }

        return TtsProcessResult.Success(new ProcessedTtsMessage
        {
            Text = processedMessage,
            VoiceName = singleVoiceName ?? _settings.Settings.SelectedSingleVoice,
            VoiceVolume = _settings.Settings.StandardVoiceVolume,
            VoiceSpeed = _settings.Settings.StandardVoiceSpeed,
            Platform = platform
        });
    }

    private bool IsTwitchTtsAllowed(
        bool isDirectTwitchIrc,
        bool isHighlightedMessage,
        string? customRewardId)
    {
        if (!isDirectTwitchIrc || !_settings.Settings.TwitchChannelPointsOnly)
        {
            return true;
        }

        if (_settings.Settings.TwitchTtsHighlightedMessages && isHighlightedMessage)
        {
            return true;
        }

        if (_settings.Settings.TwitchTtsCustomReward && !string.IsNullOrWhiteSpace(customRewardId))
        {
            string? expectedRewardId = _settings.Settings.TwitchCustomRewardId?.Trim();
            if (string.IsNullOrEmpty(expectedRewardId))
            {
                return true;
            }

            if (string.Equals(customRewardId.Trim(), expectedRewardId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            Log.Information(
                "[Twitch] Награда за баллы канала (ID: {ActualId}) пропущена — ожидается награда с ID: {ExpectedId}",
                customRewardId,
                expectedRewardId);
        }

        return false;
    }

    public void SimulatePipelineForLog(string sampleMessage)
    {
        if (string.IsNullOrWhiteSpace(sampleMessage))
            return;

        _ = ExecuteOrderedPipeline(
            rawMessage: sampleMessage,
            username: "Тест",
            platform: "Проверка",
            voiceLabel: "Тест (без озвучки)",
            isDryRun: true);
    }

    private string ExecuteOrderedPipeline(
        string rawMessage,
        string username,
        string platform,
        string voiceLabel,
        bool isDryRun = false)
    {
        var stepsOrder = ProcessingPipelineDefaults.NormalizeOrder(_settings.Settings.MessageProcessingOrder);
        var stepTraces = new List<PipelineStepTrace>(stepsOrder.Count);

        string current = rawMessage;

        for (int i = 0; i < stepsOrder.Count; i++)
        {
            var step = stepsOrder[i];
            string title = ProcessingPipelineDefaults.GetStepTitle(step.StepType);
            string before = current;

            if (step.StepType == ProcessingStepType.SpeakMessage)
            {
                string prepared = PrepareForSpeechSynthesis(current);
                current = prepared;

                string speakDetail = string.IsNullOrWhiteSpace(prepared)
                    ? "Текст пуст — озвучивание отменено"
                    : isDryRun
                        ? $"Итоговый текст для синтеза: \"{prepared}\""
                        : $"Отправлено на озвучку [{voiceLabel}]: \"{prepared}\"";

                stepTraces.Add(new PipelineStepTrace
                {
                    ZeroBasedIndex = i,
                    StepTitle = title,
                    DetailText = speakDetail,
                    WasModified = !string.Equals(before, prepared, StringComparison.Ordinal),
                    IsSpeakStep = true
                });
                continue;
            }

            if (step.StepType == ProcessingStepType.RainbowPlaceholder)
            {
                stepTraces.Add(new PipelineStepTrace
                {
                    ZeroBasedIndex = i,
                    StepTitle = title,
                    DetailText = $"Заглушка (без изменений): \"{current}\"",
                    WasModified = false
                });
                continue;
            }

            if (!step.IsEnabled)
            {
                stepTraces.Add(new PipelineStepTrace
                {
                    ZeroBasedIndex = i,
                    StepTitle = title,
                    DetailText = $"Шаг отключён — текст без изменений: \"{current}\"",
                    IsSkipped = true
                });
                continue;
            }

            current = step.StepType switch
            {
                ProcessingStepType.RemoveEmoji => ApplyRemoveEmojiStep(current),
                ProcessingStepType.ReplaceLinks => ApplyReplaceLinksStep(current),
                ProcessingStepType.WordReplacements => ApplyWordReplacementsStep(current),
                ProcessingStepType.CharReplacements => ApplyCharWordReplacementsStep(current),
                ProcessingStepType.RemoveChars => RemoveConfiguredChars(current),
                _ => current
            };

            bool changed = !string.Equals(before, current, StringComparison.Ordinal);
            string detail = changed
                ? $"Изменено: \"{before}\" → \"{current}\""
                : $"Без изменений: \"{current}\"";

            stepTraces.Add(new PipelineStepTrace
            {
                ZeroBasedIndex = i,
                StepTitle = title,
                DetailText = detail,
                WasModified = changed
            });
        }

        if (_pipelineLogService != null)
        {
            string finalStatus = string.IsNullOrWhiteSpace(current)
                ? "Пропущено (пустой результат)"
                : isDryRun
                    ? "Тестовый прогон завершён"
                    : $"Озвучено ({voiceLabel})";

            _pipelineLogService.AddEntry(new PipelineMessageLogEntry
            {
                Timestamp = DateTime.Now,
                Platform = platform,
                Username = string.IsNullOrWhiteSpace(username) ? "Аноним" : username,
                OriginalMessage = rawMessage,
                FinalStatus = finalStatus,
                Steps = stepTraces
            });
        }

        return current;
    }

    private static string ApplyRemoveEmojiStep(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string cleaned = EmojiRegex.Replace(text, string.Empty);
        return WhitespaceRegex.Replace(cleaned, " ").Trim();
    }

    private static string ApplyReplaceLinksStep(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return LinkRegex.Replace(text, "link");
    }

    private string ApplyWordReplacementsStep(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _settings.Settings.WordReplacements is not { Count: > 0 })
            return text;

        string processedMessage = text;

        // 1. Сначала заменяем фразы, содержащие пробелы (пропуская исключения)
        foreach (var kvp in _settings.Settings.WordReplacements)
        {
            if (kvp.Key.Contains(' ') && !string.IsNullOrWhiteSpace(kvp.Key))
            {
                if (IsWordException(kvp.Key))
                    continue;

                processedMessage = Regex.Replace(
                    processedMessage,
                    Regex.Escape(kvp.Key),
                    kvp.Value,
                    RegexOptions.IgnoreCase);
            }
        }

        // 2. Отдельные слова с сохранением знаков препинания
        var processed = new StringBuilder(processedMessage.Length);
        string[] words = WhitespaceRegex.Split(processedMessage);

        foreach (string word in words)
        {
            if (string.IsNullOrEmpty(word))
                continue;

            var (leading, core, trailing) = SplitPunctuation(word);

            if ((!string.IsNullOrEmpty(core) && IsWordException(core)) || IsWordException(word))
            {
                processed.Append(word);
            }
            else if (!string.IsNullOrEmpty(core) && TryGetWordReplacement(core, out string? coreReplacement))
            {
                processed.Append(leading).Append(coreReplacement).Append(trailing);
            }
            else if (TryGetWordReplacement(word, out string? directReplacement))
            {
                processed.Append(directReplacement);
            }
            else
            {
                processed.Append(word);
            }

            processed.Append(' ');
        }

        return processed.ToString().Trim();
    }

    private string ApplyCharWordReplacementsStep(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _settings.Settings.CharWordReplacements is not { Count: > 0 })
            return text;

        var processed = new StringBuilder(text.Length);
        string[] words = WhitespaceRegex.Split(text);

        foreach (string word in words)
        {
            if (string.IsNullOrEmpty(word))
                continue;

            var (leading, core, trailing) = SplitPunctuation(word);

            if ((!string.IsNullOrEmpty(core) && IsWordException(core)) || IsWordException(word))
            {
                processed.Append(word);
                processed.Append(' ');
                continue;
            }

            string target = !string.IsNullOrEmpty(core) ? core : word;

            if (TryGetCharWordReplacement(target, out string? replacement))
            {
                processed.Append(leading).Append(replacement).Append(trailing);
            }
            else if (TryGetCharWordReplacement(word, out string? directReplacement))
            {
                processed.Append(directReplacement);
            }
            else
            {
                processed.Append(word);
            }

            processed.Append(' ');
        }

        return processed.ToString().Trim();
    }

    private static string PrepareForSpeechSynthesis(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        string prepared = MultiDotRegex.Replace(text, " . ");
        prepared = Transliteration.LatinToCyrillic(prepared);
        prepared = NormalizeTransliteratedChars(prepared);
        return WhitespaceRegex.Replace(prepared, " ").Trim();
    }

    private string RemoveConfiguredChars(string text)
    {
        var charsToRemove = _settings.Settings.CharsToRemove;
        if (string.IsNullOrEmpty(text) || charsToRemove is not { Count: > 0 })
            return text;

        string result = text;
        foreach (string symbol in charsToRemove)
        {
            if (!string.IsNullOrEmpty(symbol))
            {
                result = result.Replace(symbol, string.Empty, StringComparison.Ordinal);
            }
        }

        return WhitespaceRegex.Replace(result, " ").Trim();
    }

    private static (string leading, string core, string trailing) SplitPunctuation(string word)
    {
        int start = 0;
        while (start < word.Length && char.IsPunctuation(word[start]))
            start++;

        int end = word.Length - 1;
        while (end >= start && char.IsPunctuation(word[end]))
            end--;

        if (start > end)
            return (word, string.Empty, string.Empty);

        return (word[..start], word[start..(end + 1)], word[(end + 1)..]);
    }

    private static string NormalizeTransliteratedChars(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                'q' => 'к',
                'Q' => 'К',
                'w' => 'в',
                'W' => 'В',
                'y' => 'и',
                'Y' => 'И',
                'ѵ' => 'й',
                'Ѵ' => 'Й',
                _ => c
            });
        }
        return sb.ToString();
    }

    private bool TryGetWordReplacement(string word, out string? replacement)
    {
        replacement = null;
        if (string.IsNullOrWhiteSpace(word) || IsWordException(word))
        {
            return false;
        }

        if (_settings.Settings.WordReplacements == null || _settings.Settings.WordReplacements.Count == 0)
        {
            return false;
        }

        int maxErrors = _settings.Settings.WordReplacementMaxErrors;
        if (maxErrors <= 0)
        {
            return _settings.Settings.WordReplacements.TryGetValue(word, out replacement);
        }

        return FuzzyMatcher.FindBestMatch(
            word,
            _settings.Settings.WordReplacements,
            maxErrors,
            out replacement,
            _settings.Settings.WordReplacementExceptions);
    }

    private bool IsWordException(string? word)
    {
        if (string.IsNullOrWhiteSpace(word))
            return false;

        var exceptions = _settings.Settings.WordReplacementExceptions;
        return exceptions is { Count: > 0 } && exceptions.Contains(word.Trim());
    }

    private bool TryGetCharWordReplacement(string word, out string? replacement)
    {
        replacement = null;
        if (_settings.Settings.CharWordReplacements == null || _settings.Settings.CharWordReplacements.Count == 0)
            return false;

        foreach (var (key, value) in _settings.Settings.CharWordReplacements)
        {
            if (!string.IsNullOrEmpty(key) && word.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                replacement = value;
                return true;
            }
        }

        return false;
    }
}