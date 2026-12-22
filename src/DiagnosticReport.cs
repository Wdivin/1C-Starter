namespace Starter;

// Build only from counts, fixed labels and numeric versions. Never include raw
// exceptions, command lines, paths, machine names or connection strings.
static class DiagnosticReport
{
    internal static string Create(Library data,PlatformCatalog? catalog,DateTime? scanned)
    {
        var text=new StringBuilder();
        text.AppendLine($"Стартер 1С {Updates.Display(Updates.Current)} · {DateTime.Now:dd.MM.yyyy HH:mm}");
        text.AppendLine($"Windows {Environment.OSVersion.Version} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} · .NET {Environment.Version}");
        text.AppendLine();
        int remote=data.Bases.Count(b=>b.Remote);
        text.AppendLine($"Файловых баз: {data.Bases.Count(b=>b.IsFile)} · Серверных: {remote} · Веб: {data.Bases.Count(b=>b.IsWeb)}");
        text.AppendLine($"Групп: {data.Groups.Count} · Избранных: {data.Bases.Count(b=>b.Favorite)}");
        text.AppendLine($"Клиент задан вручную: {data.Bases.Count(b=>b.Platform.Length!=0)}");
        text.AppendLine();
        text.AppendLine(scanned is {} at?$"Поиск платформ · {at:dd.MM.yyyy HH:mm}":"Поиск платформ ещё не завершён");
        if(catalog!=null)
        {
            text.AppendLine($"Проверено источников: {catalog.Sources.Count} · Без клиентов: {catalog.Sources.Count(s=>!s.Status.StartsWith("Найдено:"))}");
            foreach(var p in catalog.Clients.DistinctBy(x=>(x.Release,x.Bits,x.Clients)))
            {
                var bits=p.Bits is "x64" or "x86" or "ARM64"?p.Bits:"—";
                var source=p.Source switch {"Windows"=>"Windows","1CEStart.cfg"=>"1CEStart.cfg",_=>"вручную"};
                text.AppendLine($"  {p.Release} · {bits} · {p.Clients} · {source}");
            }
        }
        text.AppendLine();
        try
        {
            var jobs=Schedules.Jobs();
            var paused=jobs.Count(j=>{
                var b=data.Bases.Find(b=>b.Id==j.BaseId);
                var p=b?.BackupPlans.Find(p=>p.Id==j.PlanId);
                return b==null || p==null || !j.Matches(b,p);
            });
            text.AppendLine($"Заданий: {jobs.Count} · Приостановлено: {paused}");
            var events=ScheduleHistory.Recent(7);
            text.AppendLine("За 7 дней");
            foreach(var label in new[]{"Пропуск","Нужен вход","Повтор","Ошибка"})
                text.AppendLine($"  {label}: {events.Count(e=>e.Status==label)}");
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {text.AppendLine("Данные расписания недоступны.");}
        return text.ToString().TrimEnd();
    }
}

public partial class Main
{
    internal void ShowReport()
    {
        var preview=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalContentAlignment=VerticalAlignment.Top,Padding=new Thickness(10),
            Text=DiagnosticReport.Create(list,PlatformCatalog.LastScan,PlatformCatalog.LastScanAt)};
        var note=Label("Проверьте текст перед сохранением. Отчёт никуда не отправляется.");
        var panel=new DockPanel();
        DockPanel.SetDock(note,Dock.Top);
        panel.Children.Add(note);
        panel.Children.Add(preview);
        var copy=Btn("Копировать",()=>{Clipboard.SetText(preview.Text);note.Text="Отчёт скопирован.";});
        Dialog("Диагностический отчёт",panel,()=>{
            var file=new SaveFileDialog{Filter="Текстовый документ|*.txt",Title="Сохранить диагностический отчёт",
                FileName=$"Starter-{DateTime.Now:yyyyMMdd-HHmm}.txt"};
            if(!Pick(file))throw new OperationCanceledException();
            File.WriteAllText(file.FileName,preview.Text,Encoding.UTF8);
        },"Сохранить…",600,490,copy);
    }
}
