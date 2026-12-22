using System.IO.Compression;
using System.Windows.Automation;

namespace Starter;

sealed record IntegrityTarget(string Database,string Tool,string Version)
{
    internal static IntegrityTarget Resolve(Base b)
    {
        if(!b.IsFile)throw new InvalidOperationException("Проверка доступна только для файловых баз.");
        b.Validate();
        string client=Launch.Resolve(b,false);
        string tool=Path.Combine(Path.GetDirectoryName(client)!,"chdbfl.exe");
        if(!File.Exists(tool))throw new FileNotFoundException("Для выбранной платформы не найдена утилита:\n"+tool+
            "\nВыберите установку с chdbfl.exe в свойствах базы.");
        string version=FileVersionInfo.GetVersionInfo(tool).FileVersion??"";
        if(!System.Version.TryParse(version,out var v) || v.Major!=8 || v.Minor is not (3 or 5) ||
            version!=FileVersionInfo.GetVersionInfo(client).FileVersion || Platform.Architecture(tool)!=Platform.Architecture(client))
            throw new InvalidDataException("Версия или разрядность chdbfl.exe не соответствует клиенту 1С.\n"+tool);
        return new(Path.Combine(Full(b.Folder),"1Cv8.1CD"),tool,version);
    }

    internal static FileStream Exclusive(string path,bool write=false)
    {
        try
        {
            return File.Open(path,FileMode.Open,write?FileAccess.ReadWrite:FileAccess.Read,FileShare.None);
        }
        catch(IOException e) when((e.HResult & 0xffff) is 32 or 33)
        {
            throw new IOException("База занята. Закройте сеансы Предприятия и Конфигуратора и повторите проверку.\n"+path,e);
        }
        catch(UnauthorizedAccessException e)
        {
            throw new IOException((write?"Нет прав на запись в файл базы.":"Нет прав на чтение файла базы.")+"\n"+path,e);
        }
        catch(IOException e) when(e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException("Файл базы недоступен. Проверьте путь:\n"+path,e);
        }
    }

    public long Inspect()
    {
        using var f=Exclusive(Database);
        if(f.Length==0)throw new InvalidDataException("Файл 1Cv8.1CD пуст. Восстановите базу из резервной копии.");
        return f.Length;
    }

    internal static void VerifyOriginal(string database,BackupFile saved)
    {
        string path=Backup.Verified(saved);
        using var archive=ZipFile.OpenRead(path);
        var entry=archive.GetEntry("1Cv8.1CD")??throw new InvalidDataException("В страховочной копии нет 1Cv8.1CD.");
        using var copy=entry.Open();
        using var live=Exclusive(database,true);
        if(live.Length==0 || live.Length!=entry.Length || !SHA256.HashData(copy).SequenceEqual(SHA256.HashData(live)))
            throw new IOException("Содержимое базы отличается от страховочной копии. Исправление отменено.");
    }

    internal async Task<BackupFile> SafetyCopy(Base b,IProgress<BackupStep> progress)
    {
        using(var live=Exclusive(Database,true))
            if(live.Length==0)throw new InvalidDataException("Файл 1Cv8.1CD пуст.");
        // A damaged base may not open in Designer. Preserve the physical file, not a DT export.
        var plan=Backup.Special(b,"Перед исправлением");
        plan.Format="ZIP";
        var result=await Backup.Save(b,new Accounts(),plan,progress,"Перед исправлением");
        var saved=result.Files.Single();
        progress.Report(new("Проверка архива и сверка с оригиналом"));
        VerifyOriginal(Database,saved);
        return saved;
    }

    public async Task Run(Base b,bool repair,IProgress<BackupStep> progress,
        Func<string,string,Task> open)
    {
        if(Resolve(b)!=this)throw new InvalidOperationException("Платформа или база изменилась. Повторите выбор.");
        if(repair)
        {
            var saved=await SafetyCopy(b,progress);
            await open(Database,Full(saved.Path));
            return;
        }

        var folder=Directory.CreateTempSubdirectory("StarterCheck-");
        string path=Path.Combine(folder.FullName,"1Cv8.1CD");
        try
        {
            using(var source=Exclusive(Database))
            using(var target=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                Backup.Transfer(source,target,source.Length,"Подготовка временной копии для проверки",progress);
            await open(path,"");
        }
        finally
        {
            File.Delete(path);
            if(!folder.EnumerateFileSystemInfos().Any())folder.Delete();
        }
    }
}

// chdbfl is interactive. Only fill the database field of the process we launched.
// Execution and evaluation of the report stay in the original 1C window.
static class CheckerWindow
{
    internal static bool Fill(Process process,string file)
    {
        try
        {
            process.WaitForInputIdle(6000);
            for(int i=0;i<24 && !process.HasExited;i++)
            {
                process.Refresh();
                if(process.MainWindowHandle!=IntPtr.Zero)
                {
                    var root=AutomationElement.FromHandle(process.MainWindowHandle);
                    if(root.Current.ProcessId!=process.Id)return false;
                    var edits=root.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
                    var writable=edits.Cast<AutomationElement>()
                        .Where(x=>x.Current.ProcessId==process.Id && x.Current.IsEnabled)
                        .Select(x=>x.TryGetCurrentPattern(ValuePattern.Pattern,out object? obj)?obj as ValuePattern:null)
                        .Where(x=>x!=null && !x.Current.IsReadOnly).ToArray();
                    if(writable.Length==1)
                    {
                        var edit=writable[0]!;
                        if(edit.Current.Value.Length!=0)return edit.Current.Value==file;
                        edit.SetValue(file);
                        return edit.Current.Value==file;
                    }
                }
                Thread.Sleep(120);
            }
        }
        catch(Exception ex) when(ex is ElementNotAvailableException or InvalidOperationException or
            System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) {}
        return false;
    }
}
