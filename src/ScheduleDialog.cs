using System.Globalization;

namespace Starter;

static class ScheduleDialog
{
    public static (bool Accepted,ScheduleRule? Rule) Edit(string name,ScheduleRule? existing)
    {
        var rule=existing==null?new ScheduleRule():Clone(existing);
        var enabled=Check("Выполнять по расписанию на этом компьютере",existing!=null);
        var days=ScheduleRule.DayNames.Select(d=>Check(d.Name,(rule.Days&d.Mask)!=0)).ToArray();
        var time=Input(rule.Time);
        var retry=Input(rule.Retries.ToString());
        var delay=Input(rule.Delay.ToString());
        var catchUp=Check("Выполнить последний пропущенный запуск при первой возможности",rule.CatchUp);
        var fields=Stack(Header("Дни недели"),Row(days),Field("Местное время (ЧЧ:ММ)",time,width:211),
            Header("Если база занята"),Field("Число повторов (0–10)",retry,width:211),
            Field("Интервал (1–120 минут)",delay,width:211),catchUp);
        void Toggle()=>fields.IsEnabled=enabled.IsChecked==true;
        enabled.Click+=(_,_)=>Toggle();
        Toggle();
        var info=Label("Расписание работает в окне и в трее. Для работы после выхода из стартера подключите Планировщик Windows в «Сервис → Расписание копий». Сохраните свойства базы после настройки.");
        var applied=Dialog("Расписание · "+name,Stack(enabled,fields,info),()=>{
            if(enabled.IsChecked!=true)return;
            if(!TimeOnly.TryParseExact(time.Text.Trim(),["HH:mm","H:mm"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var at))
                throw new InvalidDataException("Введите местное время, например 21:30.");
            rule.Days=0;
            for(int i=0;i<days.Length;i++)if(days[i].IsChecked==true)rule.Days|=ScheduleRule.DayNames[i].Mask;
            rule.Minute=at.Hour*60+at.Minute;
            rule.Retries=int.TryParse(retry.Text,out var n)?n:-1;
            rule.Delay=int.TryParse(delay.Text,out var m)?m:0;
            rule.CatchUp=catchUp.IsChecked==true;
            var now=DateTime.Now;
            rule.Since=now.Date.AddHours(now.Hour).AddMinutes(now.Minute);
            rule.Validate();
        },"Применить",555);
        return (applied,enabled.IsChecked==true?rule:null);
    }
}

public partial class Main
{
    sealed record JobRow(ScheduledJob Job,Base? Item,BackupPlan? Plan,JobState? State)
    {
        public bool Valid=>Item!=null && Plan!=null && Job.Matches(Item,Plan);
        public string Name=>Item?.Name??"База удалена";
        public string Scenario=>Plan?.Name??"Сценарий удалён";
        public string Time=>Job.Rule.Summary;
        public string Next=>!Valid?"Приостановлено":State?.Phase==JobPhase.Retry?State.RetryAt.ToString("dd.MM HH:mm"):
            Job.Rule.Slot(DateTime.Now,true)?.ToString("dd.MM HH:mm")??"—";
        public string Status=>!Valid?"Проверьте настройки":State?.Phase switch
        {
            JobPhase.Locked=>"Нужен вход",JobPhase.Done=>"Готово",JobPhase.Retry=>"Повтор",
            JobPhase.Running=>"Запущено",JobPhase.Skipped=>"Пропуск",JobPhase.Failed=>"Ошибка",_=>"Ожидает"
        };
    }

    sealed record ScheduleLogRow(string Time,string Name,string Scenario,string Status,string Slot,string Reason);
    internal void ScheduleOverview()
    {
        var grid=new GridView{AllowsColumnReorder=false};
        foreach(var (label,member,width) in new[]{("База","Name",155),("Сценарий","Scenario",135),
            ("Расписание","Time",212),("Следующий","Next",122),("Результат","Status",138)})
            grid.Columns.Add(new GridViewColumn{Header=label,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(member)});
        var items=new ListView{View=grid,SelectionMode=SelectionMode.Single};
        var period=Combo(["Текущие задания","События за сутки","События за 7 дней","События за 30 дней"],"Текущие задания");
        period.Width=184;
        var eventGrid=new GridView{AllowsColumnReorder=false};
        foreach(var (title,field,width) in new[]{("Время","Time",135),("База","Name",180),("Сценарий","Scenario",160),("Результат","Status",146),("По плану","Slot",130)})
            eventGrid.Columns.Add(new GridViewColumn{Header=title,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(field)});
        var history=new ListView{View=eventGrid,SelectionMode=SelectionMode.Single,Visibility=Visibility.Collapsed};
        var details=Label("");
        var status=Label("");
        var dialog=new DialogWindow("Расписание копий",this){Width=830,Height=495,MinWidth=620,MinHeight=400};
        JobRow? RowNow()=>items.SelectedItem as JobRow;
        var grant=new Button();
        var retry=new Button{Content="Повторить пропуск"};
        var edit=new Button{Content="Изменить…"};
        var remove=new Button{Content="Отключить"};
        var toggle=new Button();
        bool retryAfter=false;
        void Selection()
        {
            if(period.SelectedIndex>0)
            {
                details.Text=history.SelectedItem is ScheduleLogRow row?row.Reason:"За выбранный период нет ошибок, пропусков или приостановок.";
                return;
            }
            var r=RowNow();
            remove.IsEnabled=r!=null;
            edit.IsEnabled=r is {Item:{IsWeb:false},Plan:not null};
            grant.Visibility=r?.Valid==true && !BackupPlan.IsArchive(r.Plan!.Format) && r.Item!.Cipher!=null && !r.Item.WindowsAuth?
                Visibility.Visible:Visibility.Collapsed;
            grant.Content=r?.Job.Grant==null?"Разрешить вход…":"Отозвать вход";
            retry.Visibility=r is {Valid:true,State.Phase:JobPhase.Locked}?Visibility.Visible:Visibility.Collapsed;
            string info=r==null?"Задайте расписание в F2 → Резервное копирование → Расписание.":
                !r.Valid?"Нет действующего разрешения или изменились настройки. Проверьте программу и подтвердите расписание через «Изменить».":
                $"{r.Item!.Location()} · {r.Plan!.Format} · {string.Join(", ",r.Plan.Folders)}\n"+
                (r.Job.Tool==null?"":"Программа: "+r.Job.Tool.Exe+"\n")+
                (r.State==null?"Запусков ещё не было.":$"Плановое время {r.State.Slot:dd.MM.yyyy HH:mm}. Попыток: {r.State.Attempts}. {r.State.Message}");
            details.Text=info;
        }
        void Reload()
        {
            string? id=RowNow()?.Job.Key;
            var rows=Schedules.Jobs().Select(job=>{
                var b=list.Bases.Find(x=>x.Id==job.BaseId);
                return new JobRow(job,b,b?.BackupPlans.Find(x=>x.Id==job.PlanId),Schedules.State(job));
            }).ToList();
            items.ItemsSource=rows;
            items.SelectedItem=rows.FirstOrDefault(r=>r.Job.Key==id)??rows.FirstOrDefault();
            bool on=WindowsSchedule.Enabled && WindowsSchedule.Registered();
            toggle.Content=on?"Отключить Планировщик":"Подключить Планировщик…";
            toggle.IsEnabled=rows.Count>0 || WindowsSchedule.Enabled;
            status.Text=on?"Работает и при закрытом стартере после входа в Windows.":"Пока стартер открыт, в том числе в трее.";
            Selection();
        }
        void ViewPeriod()
        {
            bool events=period.SelectedIndex>0;
            history.Visibility=events?Visibility.Visible:Visibility.Collapsed;
            items.Visibility=events?Visibility.Collapsed:Visibility.Visible;
            if(!events){Reload();return;}
            var days=period.SelectedIndex switch {1=>1,2=>7,_=>30};
            var rows=ScheduleHistory.Recent(days).Select(e=>{
                var b=list.Bases.Find(x=>x.Id==e.BaseId);
                return new ScheduleLogRow(e.At.ToString("dd.MM.yyyy HH:mm"),b?.Name??"База удалена",
                    b?.BackupPlans.Find(p=>p.Id==e.PlanId)?.Name??"Сценарий удалён",e.Status,
                    e.Slot?.ToString("dd.MM HH:mm")??"—",e.Reason);
            }).ToList();
            history.ItemsSource=rows;
            history.SelectedItem=rows.FirstOrDefault();
            Selection();
        }
        void Replace(JobRow r,ScheduledJob? next)
        {
            var jobs=Schedules.Jobs();
            jobs.RemoveAll(x=>x.Key==r.Job.Key);
            if(next!=null)jobs.Add(next);
            try {Schedules.Write(jobs);}
            finally {ReviewSchedules(true);Reload();}
        }
        items.SelectionChanged+=(_,_)=>Selection();
        edit.Click+=(_,_)=>Guard(async()=>{
            if(RowNow() is not {Item:{} b,Plan:{} plan} r)return;
            var change=ScheduleDialog.Edit(plan.Name,r.Job.Rule);
            if(!change.Accepted)return;
            if(change.Rule==null){Replace(r,null);return;}
            dialog.IsEnabled=false;
            ScheduledJob next;
            try {next=await PathProbe.Files.Read(()=>ScheduledJob.Create(b,plan,change.Rule),15000);}
            finally {dialog.IsEnabled=true;}
            if(!dialog.IsVisible)return;
            if(next.Binding==r.Job.Binding)next=next with{Grant=r.Job.Grant};
            else if(next.Tool!=null && !next.Tool.Confirm("Разрешить запуск по расписанию для «"+b.Name+"»?"))return;
            Replace(r,next);
        });
        remove.Click+=(_,_)=>Run(()=>{
            if(RowNow() is {} r && Ask($"Отключить расписание «{r.Scenario}» для «{r.Name}»? Копии сохранятся."))Replace(r,null);
        });
        grant.Click+=(_,_)=>Guard(async()=>{
            if(RowNow() is not {Valid:true,Item:{} b} r)return;
            if(r.Job.Grant!=null){Replace(r,r.Job with{Grant=null});return;}
            dialog.IsEnabled=false;
            FileStream verified;
            try {verified=await Task.Run(()=>r.Job.Tool!.Open(b,r.Plan!.Format));}
            finally {dialog.IsEnabled=true;}
            using var tool=verified;
            if(!dialog.IsVisible)return;
            if(!Ask($"Разрешить автоматический вход для «{b.Name}» · «{r.Scenario}»?\n{tool.Name}\nДля этого пользователя Windows на данном ПК будет сохранена защищённая копия данных входа Конфигуратора. Мастер-пароль не сохраняется."))return;
            var account=Credentials(b).Designer;
            Replace(r,r.Job.Permit(b,account));
        });
        retry.Click+=(_,_)=>Run(()=>{
            if(RowNow() is not {Valid:true,Item:{} b} r)return;
            if(b.Cipher!=null && vault.Locked)Unlock(vault,list);
            retryAfter=true;
            retryJob=r.Job.Key;
            dialog.Close();
        });
        toggle.Click+=(_,_)=>Run(()=>{
            bool enable=!WindowsSchedule.Enabled || !WindowsSchedule.Registered();
            if(!Ask(enable?"Разрешить запуск Starter.exe для всех этих расписаний при закрытом стартере? Задание работает в текущей учётной записи после входа в Windows. Для защищённых баз DT и CF отдельно разрешите вход.":"Отключить задание Windows? Расписание в открытом стартере продолжит работать."))return;
            WindowsSchedule.Configure(Schedules.Jobs(),enable);
            Reload();
        });
        var close=Btn("Закрыть",dialog.Close);
        close.IsCancel=true;
        close.MinWidth=96;
        close.Tag="Primary";
        var body=new DockPanel();
        var integration=new DockPanel();
        integration.Children.Add(toggle);
        integration.Children.Add(status);
        var head=Stack(Header("Расписания на этом компьютере"),integration);
        var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        foreach(var action in new[]{edit,remove,grant,retry,Btn("Обновить",Reload)})actions.Children.Add(action);
        var foot=Stack(actions,new ScrollViewer{Content=details,MaxHeight=92,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        DockPanel.SetDock(head,Dock.Top);DockPanel.SetDock(foot,Dock.Bottom);
        var tables=new Grid();
        tables.Children.Add(items);tables.Children.Add(history);
        body.Children.Add(head);body.Children.Add(foot);body.Children.Add(tables);
        history.SelectionChanged+=(_,_)=>Selection();
        period.SelectionChanged+=(_,_)=>Run(()=>{
            actions.Visibility=integration.Visibility=period.SelectedIndex>0?Visibility.Collapsed:Visibility.Visible;
            ((TextBlock)head.Children[0]).Text=period.SelectedIndex>0?"Пропуски, повторы и приостановки":"Расписания на этом компьютере";
            ViewPeriod();
        });
        dialog.Content=WithFooter(body,close,period);
        Reload();
        dialog.ShowDialog();
        if(retryAfter)Guard(Poll);
    }
}
