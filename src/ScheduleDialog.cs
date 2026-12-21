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

    internal void ScheduleOverview()
    {
        var grid=new GridView{AllowsColumnReorder=false};
        foreach(var (label,member,width) in new[]{("База","Name",155),("Сценарий","Scenario",135),
            ("Расписание","Time",212),("Следующий","Next",122),("Результат","Status",138)})
            grid.Columns.Add(new GridViewColumn{Header=label,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(member)});
        var items=new ListView{View=grid,SelectionMode=SelectionMode.Single};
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
            var r=RowNow();
            remove.IsEnabled=r!=null;
            edit.IsEnabled=r is {Item:not null,Plan:not null};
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
        void Replace(JobRow r,ScheduledJob? next)
        {
            var jobs=Schedules.Jobs();
            jobs.RemoveAll(x=>x.Key==r.Job.Key);
            if(next!=null)jobs.Add(next);
            try {Schedules.Write(jobs);}
            finally {Reload();}
        }
        items.SelectionChanged+=(_,_)=>Selection();
        edit.Click+=(_,_)=>Run(()=>{
            if(RowNow() is not {Item:{} b,Plan:{} plan} r)return;
            var change=ScheduleDialog.Edit(plan.Name,r.Job.Rule);
            if(!change.Accepted)return;
            if(change.Rule==null){Replace(r,null);return;}
            var next=ScheduledJob.Create(b,plan,change.Rule);
            if(next.Binding==r.Job.Binding)next=next with{Grant=r.Job.Grant};
            else if(next.Tool!=null && !next.Tool.Confirm("Разрешить запуск по расписанию для «"+b.Name+"»?"))return;
            Replace(r,next);
        });
        remove.Click+=(_,_)=>Run(()=>{
            if(RowNow() is {} r && Ask($"Отключить расписание «{r.Scenario}» для «{r.Name}»? Копии сохранятся."))Replace(r,null);
        });
        grant.Click+=(_,_)=>Run(()=>{
            if(RowNow() is not {Valid:true,Item:{} b} r)return;
            if(r.Job.Grant!=null){Replace(r,r.Job with{Grant=null});return;}
            using var tool=r.Job.Tool!.Open(b,r.Plan!.Format);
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
        body.Children.Add(head);body.Children.Add(foot);body.Children.Add(items);
        dialog.Content=WithFooter(body,close);
        Reload();
        dialog.ShowDialog();
        if(retryAfter)Guard(Poll);
    }
}
