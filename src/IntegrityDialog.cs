namespace Starter;

public partial class Main
{
    internal static bool? ChooseIntegrityMode(Base b,IntegrityTarget target,long length)
    {
        var repair=Check("Открыть оригинал для исправления после страховочной ZIP-копии");
        var note=Label("");
        void Describe()=>note.Text=repair.IsChecked==true?
            "Папка страховочной копии: "+Full(Backup.ActiveFolder(b))+
            "\nПосле сверки архива откроется оригинал. Исправление нужно подтвердить в самой утилите 1С.":
            $"Проверка пройдёт на временной копии. Нужно около {Cache.Format(length)} свободного места. После закрытия утилиты копия будет удалена.";
        repair.Click+=(_,_)=>Run(Describe);
        Describe();
        var body=Stack(Header(b.Name+"   ·   "+Cache.Format(length)),
            Label("Файл базы"),Label(target.Database),Label("Утилита 1С "+target.Version),Label(target.Tool),
            new Separator{Margin=new Thickness(4,8,4,6)},repair,note,
            Label("До окончания работы не открывайте базу. В окне chdbfl нажмите «Выполнить» и прочитайте результат."));
        if(!Dialog("Проверка целостности",body,()=>{},"Продолжить",600))return null;
        return repair.IsChecked==true;
    }

    async Task IntegrityDialog()
    {
        var b=Current;
        CheckNotScheduled(b);
        if(checking.Any(id=>list.Bases.Any(x=>x.Id==id && string.Equals(x.Key,b.Key,StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("Дождитесь завершения чтения конфигурации этой базы.");
        IntegrityTarget? target=null;
        long bytes=0;
        await Work("Проверка доступности файла…",async()=>
            (target,bytes)=await PathProbe.Files.Read(()=>{
                var candidate=IntegrityTarget.Resolve(b);
                return (candidate,candidate.Inspect());
            },12000));
        if(target==null)return;
        var mode=ChooseIntegrityMode(b,target,bytes);
        if(mode==null)return;
        bool repair=mode.Value;
        if(repair && !Protection.Allow(list,b,"Открыть оригинал для исправления в chdbfl"))return;

        var file=Input();
        file.IsReadOnly=true;
        var info=Label("");
        var backup=Label("");
        var details=Stack(info,Field("",file,Btn("Копировать путь",()=>Clipboard.SetText(file.Text))),backup);
        details.Visibility=Visibility.Collapsed;
        string safety="";
        bool changed=false;
        await WithProgress("Проверка целостности",async progress=>{
            await target.Run(b,repair,progress,async (path,saved)=>{
                safety=saved;
                progress.Report(new("Дождитесь результата в chdbfl и закройте утилиту"));
                await Dispatcher.InvokeAsync(()=>{
                    details.Visibility=Visibility.Visible;
                    file.Text=path;
                    info.Text=repair?"Оригинал. Для исправления установите флажок в chdbfl и нажмите «Выполнить».":
                        "Временная копия. Оставьте исправление выключенным и нажмите «Выполнить».";
                    backup.Text=repair?"Страховочная копия:\n"+saved:"Исходная база не изменяется.";
                });
                var before=repair?File.GetLastWriteTimeUtc(path):default;
                using var utility=Process.Start(new ProcessStartInfo(target.Tool){
                    UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target.Tool)!
                })??throw new IOException("Не удалось открыть chdbfl.exe.");
                try
                {
                    if(!CheckerWindow.Fill(utility,path))
                        progress.Report(new("Скопируйте путь ниже и вставьте в поле «Имя файла БД» в chdbfl"));
                }
                finally
                {
                    await utility.WaitForExitAsync();
                    changed=repair && (!File.Exists(path) || File.GetLastWriteTimeUtc(path)!=before);
                }
                if(utility.ExitCode!=0)throw new IOException($"Утилита chdbfl завершилась с кодом {utility.ExitCode}.");
            });
        },details);
        if(changed){configs.InvalidateAfterRepair(b);Refresh(b.Id);}
        Status.Text=repair?"Утилита закрыта. Страховочная копия: "+safety:
            "Утилита закрыта. Временная копия удалена.";
    }
}
