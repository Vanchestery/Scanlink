namespace Scanlink.Host;

/// <summary>Ответ бота. <paramref name="Study"/> — к какому запросу он относится, <paramref name="Closed"/> — срок по запросу уже записан.</summary>
public sealed record DeskReply(string Text, TelegramButton[][]? Rows = null, string? Study = null, bool Closed = false);

/// <summary>
/// Ответ Яна в Телеграме на запрос частного лица.
/// Кнопки задают срок, «Другое» и цена вне прайса приходят следующим числом.
/// </summary>
public sealed class YanDesk
{
    private readonly object gate = new();
    private string? pendingId;
    private Step step;
    private int pendingWait;

    public DeskReply? OnCallback(string data, PracticeDoor door, DateTimeOffset now)
    {
        if (!StudyReply.TryWait(data, out var id, out var minutes))
            return null;

        lock (gate)
        {
            var facts = door.Facts(id);
            var refused = Refuse(facts, id);
            if (refused is not null)
            {
                Clear();
                return refused;
            }

            if (minutes is null)
            {
                pendingId = id;
                step = Step.Hours;
                pendingWait = 0;
                return new DeskReply("Напишите число часов, например 4.", Study: id);
            }

            return TakeWait(door, facts!, minutes.Value, now);
        }
    }

    public DeskReply? OnText(string text, PracticeDoor door, DateTimeOffset now)
    {
        lock (gate)
        {
            if (step == Step.None || pendingId is null)
                return null;

            var words = text.Trim();
            if (step == Step.Hours)
            {
                if (!int.TryParse(words, out var hours) || hours is < 1 or > StudyReply.MaxHours)
                    return new DeskReply("Нужно число часов от 1 до 48.", Study: pendingId);
                var facts = door.Facts(pendingId);
                var refused = Refuse(facts, pendingId);
                if (refused is not null)
                {
                    Clear();
                    return refused;
                }

                return TakeWait(door, facts!, hours * 60, now);
            }

            if (!int.TryParse(words, out var rubles) || rubles is < 1 or > 1_000_000)
                return new DeskReply("Напишите стоимость в рублях.", Study: pendingId);
            return Finish(door, pendingId, rubles, pendingWait, now);
        }
    }

    private DeskReply TakeWait(PracticeDoor door, StudyFacts facts, int waitMinutes, DateTimeOffset now)
    {
        if (facts.ListRubles is int price)
            return Finish(door, facts.Id, price, waitMinutes, now);

        pendingId = facts.Id;
        pendingWait = waitMinutes;
        step = Step.Rubles;
        return new DeskReply("Напишите стоимость в рублях.", Study: facts.Id);
    }

    private DeskReply Finish(PracticeDoor door, string id, int rubles, int waitMinutes, DateTimeOffset now)
    {
        var fault = door.AcceptPrivate(id, rubles, waitMinutes, now);
        Clear();
        if (fault == StudyFault.Closed)
            return new DeskReply("Срок уже записан.", Study: id, Closed: true);
        if (fault != StudyFault.None)
            return new DeskReply("Срок записать не удалось. Подтвердите его в кабинете.", Study: id);
        return new DeskReply("Записано: " + StudyReply.About(waitMinutes) + ", " + rubles + " ₽.", Study: id, Closed: true);
    }

    private static DeskReply? Refuse(StudyFacts? facts, string id)
    {
        if (facts is null || facts.SenderName.Length > 0)
            return new DeskReply("Этот запрос не ждёт срок.", Study: facts is null ? null : id, Closed: facts is not null);
        if (facts.AgreedRubles is not null && facts.WaitMinutes is not null)
            return new DeskReply("Срок уже записан.", Study: id, Closed: true);
        return null;
    }

    private void Clear()
    {
        step = Step.None;
        pendingId = null;
        pendingWait = 0;
    }

    private enum Step
    {
        None,
        Hours,
        Rubles,
    }
}
