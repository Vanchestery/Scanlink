namespace Scanlink.Web;

public static class IcuCatalog
{
    public static readonly ProtocolGroup[] Groups =
    [
        new("Описание фоновой ЭЭГ-активности",
        [
            Field("icu-occipital", "Доминирующий затылочный ритм",
            [
                Ok("Сохранен"),
                Warn("Отсутствует"),
            ]),
            Field("icu-frequency", "Доминирующая частота фонового ритма",
            [
                Ok("Альфа, бета-активность"),
                Warn("Тета-активность"),
                Bad("Дельта-активность"),
            ]),
            Field("icu-continuity", "Непрерывность фоновой ритмики",
            [
                Ok("Непрерывная"),
                Warn("Близкая к непрерывной"),
                Warn("Прерывистая"),
                Bad("Вспышка-подавление"),
            ]),
            Field("icu-symmetry", "Симметричность по полушариям",
            [
                Ok("Симметрична"),
                Warn("Умеренная асимметрия (≤ 50% по амплитуде или ≤ 1Гц по частоте)"),
                Bad("Значимая асимметрия (> 50% по амплитуде или > 1Гц по частоте)"),
            ]),
            Field("icu-amplitude", "Амплитуда фона",
            [
                Ok("Нормальная (>20 мкВ)"),
                Warn("Высокоамплитудная (>150 мкВ)"),
                Warn("Снижена (10-20 мкВ)"),
                Bad("Подавлена (<10 мкВ)"),
                Bad("Изоэлектрическая (<2 мкВ)"),
            ]),
            Field("icu-gradient", "Лобно-затылочный градиент",
            [
                Ok("Сохранен"),
                Warn("Отсутствует"),
                Bad("Инвертирован"),
            ]),
            Field("icu-breach", "Бреш-эффект",
            [
                Ok("Отсутствует"),
                Warn("Нечеткий"),
                Bad("Выражен"),
            ]),
            Field("icu-reactivity", "Реактивность ЭЭГ",
            [
                Ok("Сохранена"),
                Warn("Отсутствует"),
                None("Неясно"),
            ]),
            Field("icu-dynamics", "Динамика фоновой активности",
            [
                Ok("Сохранена"),
                Bad("Отсутствует"),
            ]),
            Field("icu-sleep", "Компоненты II фазы сна",
            [
                Ok("Нормальные"),
                Warn("Измененные"),
                Bad("Отсутствует"),
            ]),
            Field("icu-cyclic", "Циклично-повторяющиеся паттерны при энцефалопатии",
            [
                Ok("Присутствуют"),
                Warn("Отсутствует"),
                None("Неясно"),
            ]),
        ]),
        new("Описание эпилептиформной активности",
        [
            Field("icu-epileptiform", "Наличие эпилептиформной активности",
            [
                Ok("Отсутствует"),
                Warn("Присутствуют"),
            ]),
            Field("icu-spatial", "Пространственная локализация",
            [
                Ok("—"),
                Warn("Фокальная"),
                Warn("Латерализованная"),
                Bad("Генерализованная"),
            ]),
            Field("icu-timing", "Представленность по времени",
            [
                Ok("—"),
                Warn("Единичные вспышки"),
                Warn("Периодический паттерн"),
                Bad("Эпилептический статус"),
            ]),
            Field("icu-pattern", "Доминирующий эпилептиформный паттерн",
            [
                Ok("—"),
                Warn("Ритмическая дельта-активность"),
                Warn("Единичные разряды"),
                Warn("Периодические разряды"),
                Warn("Острые волны"),
                Warn("Пик-волна, полипик-волна"),
                Warn("Гипсаритмия"),
            ]),
        ]),
    ];

    private static ProtocolField Field(string key, string title, ProtocolChoice[] choices) =>
        new(key, title, choices);

    private static ProtocolChoice Ok(string text) => new(text, "ok");

    private static ProtocolChoice Warn(string text) => new(text, "warn");

    private static ProtocolChoice Bad(string text) => new(text, "bad");

    private static ProtocolChoice None(string text) => new(text, "none");
}
