namespace Scanlink.Web;

public sealed record ProtocolChoice(string Text, string Tone);

public sealed record ProtocolField(string Key, string Title, ProtocolChoice[] Choices);

public sealed record ProtocolGroup(string Title, ProtocolField[] Fields);

public static class RoutineCatalog
{
    public static readonly ProtocolGroup[] Groups =
    [
        new("Описание фоновой ЭЭГ-активности",
        [
            Field("background-frequency", "Доминирующая частота фонового ритма",
            [
                Ok("Соответствует возрастной норме (альфа-диапазон и выше)"),
                Warn("Умеренно-замедленная (тета-диапазон)"),
                Bad("Замедленная (дельта-диапазон)"),
            ]),
            Field("amplitude", "Амплитуда ЭЭГ-сигнала",
            [
                Ok("Нормальная (> 20 мкВ)"),
                Warn("Снижена (10-20 мкВ)"),
            ]),
            Field("continuity", "Непрерывность фоновой ритмики",
            [
                Ok("Непрерывна"),
                Warn("Паттерн вспышка-подавление"),
                Bad("Подавлена (амплитуда < 10 мкВ)"),
            ]),
            Field("symmetry", "Симметричность по полушариям",
            [
                Ok("Симметрична"),
                Warn("Легкая асимметрия (≤ 50% по амплитуде или ≤ 1 Гц по частоте)"),
                Bad("Выраженная асимметрия (> 50% по амплитуде или > 1 Гц по частоте)"),
            ]),
            Field("occipital", "Доминирующий затылочный ритм",
            [
                Ok("Регистрируется альфа-ритм"),
                Warn("Замедлен"),
                Bad("Отсутствует"),
            ]),
            Field("gradient", "Лобно-затылочный градиент",
            [
                Ok("Сохранен"),
                Warn("Отсутствует"),
            ]),
        ]),
        new("Пробы с открыванием и закрыванием глаз",
        [
            Field("eye-reactivity", "Реактивность на открывание глаз",
            [
                Ok("Сохранена"),
                Warn("Отсутствует"),
            ]),
            Field("alpha-depression", "Депрессия альфа-ритма при открывании глаз",
            [
                Ok("Выраженная"),
                Warn("Невыраженная"),
            ]),
            Field("alpha-recovery", "Восстановление альфа-ритма при закрывании глаз",
            [
                Ok("Полное"),
                Warn("Частичное"),
                Bad("Отсутствует"),
            ]),
        ]),
        new("Ритмическая фотостимуляция",
        [
            Field("photic", "Реакция на ритмическую фотостимуляцию",
            [
                Ok("Реакция усвоения ритма"),
                Warn("Отсутствует"),
                Bad("Фотопароксизмальный ответ"),
            ]),
        ]),
        new("Гипервентиляция",
        [
            Field("hyperventilation", "Реакция на гипервентиляцию",
            [
                Ok("Физиологическая реакция"),
                Warn("Единичные эпилептиформные графоэлементы"),
                Bad("Зарегистрирован паттерн приступа"),
            ]),
        ]),
        new("Доминирующий ЭЭГ-паттерн",
        [
            Field("pattern", "Доминирующий ЭЭГ-паттерн",
            [
                Ok("Нормальный"),
                Warn("Замедление фоновой активности"),
                Warn("Ритмическая дельта-активность"),
                Warn("Локализованная ритмическая дельта-активность"),
                Warn("Генерализованная ритмическая дельта-активность"),
                Bad("Локализованная эпилептиформная активность"),
                Bad("Генерализованная эпилептиформная активность"),
            ]),
            Field("lateralization", "Латерализация доминирующего паттерна",
            [
                None("—"),
                None("Слева"),
                None("Справа"),
            ]),
            Field("localization", "Локализация доминирующего паттерна",
            [
                None("—"),
                None("Лобная"),
                None("Лобно-височная"),
                None("Височная"),
                None("Теменная"),
                None("Затылочная"),
            ]),
        ]),
    ];

    public static IEnumerable<ProtocolField> Fields => Groups.SelectMany(group => group.Fields);

    public static string ToneOf(ProtocolField field, string? text) =>
        field.Choices.FirstOrDefault(choice => choice.Text == text)?.Tone ?? "none";

    private static ProtocolField Field(string key, string title, ProtocolChoice[] choices) =>
        new(key, title, choices);

    private static ProtocolChoice Ok(string text) => new(text, "ok");

    private static ProtocolChoice Warn(string text) => new(text, "warn");

    private static ProtocolChoice Bad(string text) => new(text, "bad");

    private static ProtocolChoice None(string text) => new(text, "none");
}

public sealed class ReportDraft
{
    public bool IncludePatient { get; set; } = true;

    public bool IncludeDoctor { get; set; } = true;

    public string CatalogId { get; set; } = ProtocolCatalogs.RoutineId;

    public string? SavedName { get; set; }

    public string PatientName { get; set; } = "";

    public string Sex { get; set; } = "";

    public int Age { get; set; }

    public int AgeMonths { get; set; }

    public string Diagnosis { get; set; } = "";

    public string Conclusion { get; set; } = "";

    public string DoctorName { get; set; } = "";

    public string Institution { get; set; } = "";

    public string? LogoDataUrl { get; set; }

    public ProtocolCatalog Catalog => ProtocolCatalogs.ById(CatalogId);

    public Dictionary<string, string> Answers { get; } = ProtocolCatalogs.AllFields.ToDictionary(
        field => field.Key,
        field => field.Choices[0].Text);

    public string Answer(string key) => Answers.TryGetValue(key, out var text) ? text : "";

    public void Apply(SavedProtocolTemplate template)
    {
        CatalogId = ProtocolCatalogs.ById(template.CatalogId).Id;
        SavedName = template.Name;
        Conclusion = template.Conclusion ?? "";
        foreach (var (key, text) in template.Answers)
        {
            if (Answers.ContainsKey(key))
                Answers[key] = text;
        }
    }
}
