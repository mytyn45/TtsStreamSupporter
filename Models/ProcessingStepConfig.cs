using System.Collections.Generic;
using System.Linq;

namespace TtsStreamSupporter.Models;

public enum ProcessingStepType
{
    RemoveEmoji,
    ReplaceLinks,
    WordReplacements,
    CharReplacements,
    RemoveChars,
    RainbowPlaceholder,
    SpeakMessage
}

public class ProcessingStepConfig
{
    public ProcessingStepType StepType { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public static class ProcessingPipelineDefaults
{
    public static readonly ProcessingStepType[] DefaultMovableOrder =
    [
        ProcessingStepType.RemoveEmoji,
        ProcessingStepType.ReplaceLinks,
        ProcessingStepType.WordReplacements,
        ProcessingStepType.CharReplacements,
        ProcessingStepType.RemoveChars,
        ProcessingStepType.RainbowPlaceholder
    ];

    public static List<ProcessingStepConfig> CreateDefaultOrder()
    {
        var list = DefaultMovableOrder
            .Select(t => new ProcessingStepConfig { StepType = t, IsEnabled = true })
            .ToList();

        list.Add(new ProcessingStepConfig
        {
            StepType = ProcessingStepType.SpeakMessage,
            IsEnabled = true
        });

        return list;
    }

    public static List<ProcessingStepConfig> NormalizeOrder(IEnumerable<ProcessingStepConfig>? saved)
    {
        if (saved == null)
            return CreateDefaultOrder();

        var seen = new HashSet<ProcessingStepType>();
        var result = new List<ProcessingStepConfig>(7);

        foreach (var item in saved)
        {
            if (item == null || item.StepType == ProcessingStepType.SpeakMessage)
                continue;

            if (DefaultMovableOrder.Contains(item.StepType) && seen.Add(item.StepType))
            {
                result.Add(new ProcessingStepConfig
                {
                    StepType = item.StepType,
                    IsEnabled = item.StepType == ProcessingStepType.RainbowPlaceholder || item.IsEnabled
                });
            }
        }

        // Если какие-то шаги отсутствовали в сохранённом конфиге — добавляем их перед финальным шагом
        foreach (var defaultStep in DefaultMovableOrder)
        {
            if (seen.Add(defaultStep))
            {
                result.Add(new ProcessingStepConfig
                {
                    StepType = defaultStep,
                    IsEnabled = true
                });
            }
        }

        // 7-й пункт (озвучивание сообщения) всегда строго последний и всегда включён
        result.Add(new ProcessingStepConfig
        {
            StepType = ProcessingStepType.SpeakMessage,
            IsEnabled = true
        });

        return result;
    }

    public static string GetStepTitle(ProcessingStepType type) => type switch
    {
        ProcessingStepType.RemoveEmoji => "Удаление эмодзи",
        ProcessingStepType.ReplaceLinks => "Переделывание ссылок в слово \"link\"",
        ProcessingStepType.WordReplacements => "Замена слов",
        ProcessingStepType.CharReplacements => "Замена символов",
        ProcessingStepType.RemoveChars => "Удаление символов",
        ProcessingStepType.RainbowPlaceholder => "Заглушка для радуги",
        ProcessingStepType.SpeakMessage => "Озвучивание сообщения",
        _ => type.ToString()
    };

    public static string GetStepSubtitle(ProcessingStepType type) => type switch
    {
        ProcessingStepType.RemoveEmoji => "Вырезает эмодзи и пиктограммы из текста сообщения",
        ProcessingStepType.ReplaceLinks => "Заменяет URL-адреса и ссылки на слово \"link\"",
        ProcessingStepType.WordReplacements => "Применяет словарь замены слов и фраз (с учётом мягкого сравнения и исключений)",
        ProcessingStepType.CharReplacements => "Заменяет слово целиком, если в нём найден указанный символ",
        ProcessingStepType.RemoveChars => "Удаляет заданные пользователем символы из сообщения",
        ProcessingStepType.RainbowPlaceholder => "Ничего не делает — просто заглушка для 7 цветов радуги",
        ProcessingStepType.SpeakMessage => "Финальная транслитерация и отправка в очередь озвучивания (всегда 7-й шаг)",
        _ => string.Empty
    };
}
