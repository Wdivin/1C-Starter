namespace Starter;

public partial class Main
{
    readonly System.Windows.Threading.DispatcherTimer scheduleTimer=new(){Interval=TimeSpan.FromSeconds(20)};
    bool polling;
    string? scheduledKey;
    string? retryJob;
    readonly HashSet<string> offered=[];

    void CheckNotScheduled(Base b)
    {
        if(string.Equals(b.Key,scheduledKey,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Для этой базы уже выполняется резервное копирование по расписанию.");
    }

    async Task ApplyScheduleEdits(Base b)
    {
        try
        {
            var edited=b.BackupPlans.Where(p=>p.ScheduleEdited && p.Schedule!=null).ToArray();
            var prepared=new Dictionary<Guid,ScheduledJob>();
            if(edited.Length!=0)
                await Work("Проверка программ для расписания…",async()=>prepared=await PathProbe.Files.Read(
                    ()=>edited.ToDictionary(p=>p.Id,p=>ScheduledJob.Create(b,p,p.Schedule!)),20000));
            Schedules.Apply(b,confirmTool:true,prepared:prepared);
            if(Schedules.Jobs().Any(j=>j.BaseId==b.Id && b.BackupPlans.Any(p=>p.Id==j.PlanId && !j.Matches(b,p))))
                Tell("Параметры задания изменились. Для возобновления подтвердите расписание в «Сервис → Расписание копий».");
        }
        catch(Exception e){Tell("Свойства сохранены. Проверьте расписание в меню «Сервис».\n"+e.Message,true);}
        finally {ReviewSchedules(true);}
    }

    Library? reviewedSchedules;
    bool editingBackup;
    void ReviewSchedules(bool force=false)
    {
        if(!sessionRunning || !force && (reviewedSchedules==list || busy || editingBackup))return;
        reviewedSchedules=list;
        try
        {
            if(!File.Exists(Schedules.Book))return;
            int added=ScheduleHistory.Reconcile(list,Schedules.Jobs());
            if(added>0)NotifySchedule($"Приостановлено заданий: {added}. Проверьте настройки.");
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {NotifySchedule("Не удалось проверить расписания. "+ex.Message);}
    }

    void InitSchedules()
    {
        scheduleTimer.Tick+=(_,_)=>Guard(Poll);
        SessionStarted+=()=>{
            SystemEvents.PowerModeChanged+=PowerChanged;
            scheduleTimer.Start();
            Run(()=>{
                if(File.Exists(Schedules.Notice))
                {
                    var message=File.ReadAllText(Schedules.Notice);
                    Tell("Резервирование по расписанию\n"+message+"\nПодробности — Сервис → Расписание копий.",true);
                    File.Delete(Schedules.Notice);
                }
            });
            Guard(Poll);
        };
        Closed+=(_,_)=>{
            SystemEvents.PowerModeChanged-=PowerChanged;
            scheduleTimer.Stop();
        };
    }

    internal void PowerChanged(object sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode!=PowerModes.Resume)return;
        Dispatcher.InvokeAsync(()=>{if(sessionRunning)Guard(Poll);});
    }

    async Task Poll()
    {
        if(polling || busy || preparing || !IsEnabled || !File.Exists(Schedules.Book))return;
        polling=true;
        try
        {
            foreach(var job in Schedules.Jobs())
            {
                if(!sessionRunning || busy || !IsEnabled || OwnedWindows.Cast<Window>().Any(w=>w is not GuideWindow))break;
                var b=list.Bases.Find(x=>x.Id==job.BaseId);
                var plan=b?.BackupPlans.Find(x=>x.Id==job.PlanId);
                if(b==null || plan==null || !job.Matches(b,plan) ||
                    checking.Any(id=>list.Bases.Any(x=>x.Id==id && b.Key.Equals(x.Key,StringComparison.OrdinalIgnoreCase))))continue;
                var now=DateTime.Now;
                if(job.Rule.Slot(now) is not DateTime slot)continue;
                var last=Schedules.State(job);
                bool retry=last?.Phase==JobPhase.Locked && last.Slot==slot && !vault.Locked &&
                    (retryJob==job.Key || IsActive && offered.Add(job.Key+slot.Ticks) &&
                    Ask($"Хранилище открыто. Повторить пропущенное задание «{plan.Name}» базы «{b.Name}»?"));
                if(retryJob==job.Key)retryJob=null;
                if(last!=null && last.Slot==slot && last.Phase!=JobPhase.Running && !retry &&
                    (last.Phase!=JobPhase.Retry || last.RetryAt>now))continue;
                scheduledKey=b.Key;
                Status.Text="По расписанию · "+b.Name+" · "+plan.Name;
                JobState? result;
                try
                {
                    result=await Task.Run(()=>Schedules.Run(job,b,plan,now,
                        ()=>Dispatcher.Invoke(()=>job.LoginFor(b,plan,vault)),retry));
                }
                finally {scheduledKey=null;}
                if(result==null)continue;
                if(result.Phase==JobPhase.Failed)ReviewSchedules(true);
                if(result.Phase==JobPhase.Done)Status.Text="Копия по расписанию готова · "+b.Name;
                else NotifySchedule(b.Name+" · "+result.Message);
            }
        }
        catch(Exception e)
        {
            NotifySchedule(e.Message);
        }
        finally {polling=false;}
    }

    void NotifySchedule(string message)
    {
        string line=message.Split('\n')[0]+" · Сервис → Расписание копий";
        Status.Text=line;
        if(tray?.Visible==true)
            tray.ShowBalloonTip(6000,"Резервное копирование",line,System.Windows.Forms.ToolTipIcon.Warning);
    }
}
