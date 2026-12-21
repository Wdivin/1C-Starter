namespace Starter;

// This local journal is separate from the claim files used to prevent duplicate jobs.
internal sealed record ScheduleEvent(DateTime At,Guid BaseId,Guid PlanId,string Status,string Reason,DateTime? Slot=null)
{
    internal string Key=>BaseId.ToString("N")+"-"+PlanId.ToString("N");
}

static class ScheduleHistory
{
    const string Paused="Приостановлено";
    static readonly object Sync=new();
    static string Journal=>Path.Combine(Schedules.DirectoryName,"events.json");
    sealed record Book(List<ScheduleEvent> Events,List<string> Suspended);
    static Book Read()
    {
        if(!File.Exists(Journal))return new([],[]);
        try
        {
            var book=JsonSerializer.Deserialize<Book>(File.ReadAllText(Journal));
            if(book is {Events:not null,Suspended:not null} && book.Events.All(e=>e!=null))return book;
        }
        catch(JsonException) {}
        throw new InvalidDataException("Не удалось прочитать журнал расписаний.");
    }

    internal static ScheduleEvent[] Recent(int days)
    {
        lock(Sync)return Read().Events.Where(e=>e.At>=DateTime.Now.AddDays(-days)).OrderByDescending(e=>e.At).ToArray();
    }
    static void Save(Book book)
    {
        var since=DateTime.Now.AddDays(-30);
        book.Events.RemoveAll(e=>e.At<since);
        Atomic(Journal,JsonSerializer.Serialize(book));
    }
    internal static void Record(ScheduledJob job,JobState state)
    {
        string? status=state.Phase switch {
            JobPhase.Locked=>"Нужен вход",JobPhase.Skipped=>"Пропуск",JobPhase.Failed=>"Ошибка",
            JobPhase.Retry=>"Повтор",_=>null};
        if(status==null)return;
        // A logging failure must never turn a completed attempt into another run.
        try
        {
            lock(Sync)
            {
                var book=Read();
                book.Events.Add(new(DateTime.Now,job.BaseId,job.PlanId,status,state.Message,state.Slot));
                Save(book);
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        {Trace.TraceWarning("Не удалось записать журнал расписаний.");}
    }

    internal static int Reconcile(Library list,IEnumerable<ScheduledJob> jobs)
    {
        lock(Sync)
        {
            var book=Read();
            var paused=new List<string>();
            int added=0;
            foreach(var job in jobs)
            {
                var b=list.Bases.Find(x=>x.Id==job.BaseId);
                var plan=b?.BackupPlans.Find(p=>p.Id==job.PlanId);
                if(b!=null && plan!=null && job.Matches(b,plan))continue;
                paused.Add(job.Key);
                if(book.Suspended.Contains(job.Key))continue;
                var reason=b==null?"Базы нет в списке.":plan==null?"Сценарий удалён.":
                    "Проверьте параметры задания и подтвердите его через «Изменить».";
                book.Events.Add(new(DateTime.Now,job.BaseId,job.PlanId,Paused,reason));
                added++;
            }
            if(!book.Suspended.SequenceEqual(paused))Save(book with{Suspended=paused});
            return added;
        }
    }
}
