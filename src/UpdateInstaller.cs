using System.ComponentModel;

namespace Starter;

static partial class Updates
{
    static bool InFolder(string path,string folder)=>string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),StringComparison.OrdinalIgnoreCase);

    static string FileHash(string path)
    {
        using var file=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    static bool Regular(string path)=>File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    // Older starters only supplied a PID. Do not mistake an unrelated EXE in
    // the parent directory for a copy of Starter when that PID is gone.
    internal static bool IsStarter(string path)
    {
        try
        {
            if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !Regular(path))return false;
            var info=FileVersionInfo.GetVersionInfo(path);
            return info.OriginalFilename=="Starter.dll" && Version.TryParse(info.FileVersion,out _) &&
                (info is {CompanyName:"Wdivin",ProductName:"Стартер 1С"} or {CompanyName:"Starter",ProductName:"Starter"});
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or Win32Exception){return false;}
    }

    static DirectoryInfo Stage(string staged)
    {
        var dir=new FileInfo(staged).Directory;
        if(dir?.Name!=".update" || dir.Parent==null || dir.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            !string.Equals(Path.GetFileName(staged),"Starter.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Неверная папка обновления.");
        return dir;
    }

    internal static string Target(string staged,string? name,Func<string[],string?> choose)
    {
        var folder=Stage(staged).Parent!.FullName;
        if(name==null)
        {
            var choices=Directory.EnumerateFiles(folder,"*.exe",SearchOption.TopDirectoryOnly)
                .Where(IsStarter).Select(f=>Path.GetFileName(f)).OrderBy(x=>x).ToArray();
            name=choices.Length switch {
                0=>throw new FileNotFoundException("В папке нет доступного EXE стартера. Проверьте путь: "+folder),
                1=>choices[0],
                _=>choose(choices)??throw new OperationCanceledException()
            };
        }
        if(string.IsNullOrWhiteSpace(name) || name!=Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new InvalidDataException("Недопустимое имя обновляемого файла.");
        var target=Path.Combine(folder,name);
        if(!InFolder(target,folder) || !IsStarter(target))
            throw new IOException("Файл стартера недоступен или не распознан: "+target);
        return target;
    }

    static string? ChooseTarget(string[] names)
    {
        var choice=new ComboBox{ItemsSource=names,SelectedIndex=-1};
        return Dialog("Обновление стартера",Stack(Label("В папке несколько копий стартера. Выберите файл, из которого запустили обновление."),
            Label(Directory.GetParent(Path.TrimEndingDirectorySeparator(Root))!.FullName),choice),()=>{
                if(choice.SelectedIndex<0)throw new InvalidOperationException("Выберите файл стартера.");
            },"Обновить")?choice.SelectedItem as string:null;
    }

    static Process? Parent(int pid)
    {
        try {return Process.GetProcessById(pid);}
        catch(ArgumentException){return null;}
    }

    static string? ParentName(Process? parent,string folder)
    {
        try
        {
            var file=parent?.MainModule?.FileName;
            return file!=null && InFolder(file,folder) && IsStarter(file)?Path.GetFileName(file):null;
        }
        catch(Exception ex) when(ex is Win32Exception or InvalidOperationException or NotSupportedException){return null;}
    }

    static Process LaunchInstalled(string file,params string[] args)
    {
        var info=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)!};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException("Не удалось запустить "+file);
    }

    internal static void Install(string staged,int pid,bool restart,string? name,string? expectedHash,
        Action<string> report,int waitMilliseconds=30000)
    {
        var folder=Stage(staged).Parent!.FullName;
        using var parent=Parent(pid);
        var observed=ParentName(parent,folder);
        if(observed!=null && name!=null && !observed.Equals(name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Имя запущенной копии не совпало с именем для обновления.");
        var target=Target(staged,name??observed,ChooseTarget);
        var original=expectedHash??FileHash(target);
        try
        {
            if(parent!=null && !parent.WaitForExit(waitMilliseconds))
                throw new TimeoutException("За 30 секунд прежний процесс не завершился. Закройте его кнопкой «Выход» и повторите обновление.");
            using var started=Replace(staged,target,restart,true,original);
        }
        catch(Exception error)
        {
            Environment.ExitCode=1;
            if(restart && parent!=null && !parent.HasExited)
            {
                bool signaled=false;
                try {signaled=Startup.ActivateRunning(folder);}
                catch(UnauthorizedAccessException){ /* Still report the timeout. */ }
                var reason=signaled?"Окну прежней версии отправлен запрос на открытие.":
                    "Если прежний процесс завершится до закрытия сообщения, стартер откроется снова.";
                report($"Обновление не установлено.\n{target}\n\n{error.Message}\n{reason}");
                if(!parent.HasExited)return;
                if(IsStarter(target) && FileHash(target)==original)
                {
                    using var recovered=LaunchInstalled(target,"--update-recovery");
                }
                return;
            }
            string result="";
            if(restart)
            {
                try
                {
                    if(IsStarter(target) && FileHash(target)==original)
                    {
                        using var previous=LaunchInstalled(target,"--update-recovery");
                        result="Запущена предыдущая версия.";
                    }
                    else result="Проверьте файл стартера и его резервную копию перед запуском.";
                }
                catch(Exception ex){result="Не удалось открыть предыдущую версию. "+ex.Message;}
            }
            report($"Обновление не установлено.\n{target}\n\n{error.Message}\n{result}".TrimEnd());
        }
    }

    // Also used by isolated tests without launching an extra maintenance process.
    internal static Process? Apply(string staged,bool restart)
        =>Replace(staged,Target(staged,null,ChooseTarget),restart,false);

    static Process? Replace(string staged,string target,bool restart,bool installer,string? original=null)
    {
        var directory=Stage(staged);
        var r=Verify(File.ReadAllText(Path.Combine(directory.FullName,"release.json")));
        using var file=File.OpenRead(staged);
        Validate(staged,r);
        if(!Newer(Version.Parse(r.Version),Version.Parse(FileVersionInfo.GetVersionInfo(target).FileVersion!)))
        {
            if(installer)throw new InvalidOperationException("Установлена та же или более новая версия.");
            return null;
        }
        var replacement=target+"."+Guid.NewGuid().ToString("N")+".new";
        try
        {
            File.Copy(staged,replacement);
            Validate(replacement,r);
            if(original!=null && (!IsStarter(target) || FileHash(target)!=original))
                throw new IOException("Обновляемый файл изменился после запуска.");
            File.Replace(replacement,target,target+".previous");
        }
        finally {File.Delete(replacement);}
        if(!restart && !installer)return null;
        try
        {
            using var installed=File.OpenRead(target);
            Validate(target,r);
            if(!installer)return LaunchInstalled(target);
            if(restart)return LaunchInstalled(target,"--updated",Environment.ProcessId.ToString());
            try {return LaunchInstalled(target,"--cleanup-update",Environment.ProcessId.ToString());}
            catch(Exception ex) when(ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                // The version is installed. A normal start also collects verified leftovers.
                return null;
            }
        }
        catch
        {
            if(restart && File.Exists(target+".previous") && FileHash(target)==r.Hash)
                File.Replace(target+".previous",target,null);
            throw;
        }
    }

    // Only remove a signed staging pair, never an entire directory tree.
    internal static void CleanStage(string folder,Version installed)
    {
        var stage=Path.Combine(folder,".update");
        var exe=Path.Combine(stage,"Starter.exe");
        var manifest=Path.Combine(stage,"release.json");
        try
        {
            if(!Directory.Exists(stage) || File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint) ||
                !Regular(manifest) || !Regular(exe))return;
            var r=Verify(File.ReadAllText(manifest));
            if(Newer(Version.Parse(r.Version),installed))return;
            Validate(exe,r);
            File.Delete(exe);
            File.Delete(manifest);
            if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or CryptographicException or FormatException or ArgumentException or Win32Exception)
        {
            Trace.TraceWarning("Папка обновления занята или файлы не прошли проверку.");
        }
    }

    internal static void WaitForInstaller(int pid)
    {
        using var installer=Parent(pid);
        installer?.WaitForExit(5000);
    }
}
