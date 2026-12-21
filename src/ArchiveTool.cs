namespace Starter;

record ArchivePaths(string SevenZip="",string Rar="")
{
    static string Settings=>Path.Combine(Data,"archivers.json");
    public static ArchivePaths Read()=>File.Exists(Settings)
        ?JsonSerializer.Deserialize<ArchivePaths>(File.ReadAllText(Settings))??new():new();
    public void Save(){Validate();SaveValidated();}
    internal void Validate()
    {
        foreach(var (path,seven) in new[]{(SevenZip,true),(Rar,false)})
        {
            if(path=="")continue;
            var file=Path.GetFileName(Full(path)).ToLowerInvariant();
            if(!File.Exists(Full(path)) || (seven ? file is not ("7z.exe" or "7za.exe") : file!="rar.exe"))
                throw new InvalidDataException(seven?"Выберите 7z.exe или 7za.exe.":"Выберите консольный Rar.exe из комплекта WinRAR.");
        }
    }
    internal void SaveValidated()=>ProfileRecovery.Write(Settings,JsonSerializer.Serialize(this,Json));

    static IEnumerable<string> Folders(bool seven)
    {
        string dir=seven?"7-Zip":"WinRAR";
        yield return Full(Path.Combine("Tools",dir));
        yield return Full("Tools");
        foreach(var root in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData})
        {
            string path=Environment.GetFolderPath(root);
            if(path.Length!=0)yield return Path.Combine(path,root==Environment.SpecialFolder.LocalApplicationData?"Programs":"",dir);
        }
        foreach(var path in (Environment.GetEnvironmentVariable("PATH")??"").Split(';',StringSplitOptions.RemoveEmptyEntries))
        {
            string value=path.Trim().Trim('"');
            if(Path.IsPathFullyQualified(value))yield return value;
        }
    }

    string? Find(bool seven,bool readRar=false)
    {
        string manual=seven?SevenZip:Rar;
        string[] names=seven?(readRar?["7z.exe"]:["7z.exe","7za.exe"]):(readRar?["Rar.exe","UnRAR.exe"]:["Rar.exe"]);
        if(manual!="" && names.Contains(Path.GetFileName(manual),StringComparer.OrdinalIgnoreCase) && File.Exists(Full(manual)))
            return Full(manual);
        return Folders(seven).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(dir=>names.Select(name=>Path.Combine(dir,name))).FirstOrDefault(File.Exists);
    }

    public ArchiveTool Resolve(string format,bool extract=false)
    {
        if(format is not ("RAR" or "7z"))throw new InvalidDataException("Неизвестный архивный формат.");
        string? exe=format=="7z"?Find(true):extract?Find(true,true)??Find(false,true):Find(false);
        if(exe==null)
        {
            string required=format=="7z"?"7-Zip (7z.exe или 7za.exe)":extract?"7-Zip (7z.exe), Rar.exe или UnRAR.exe":"Rar.exe из комплекта WinRAR";
            throw new FileNotFoundException($"Для {(extract?"распаковки":"создания")} {format} нужен {required}. Укажите путь в «Сервис → Настройки → Архиваторы».");
        }
        return new(exe);
    }
}

// Only a single data stream is exchanged with the archiver. It never chooses the output file.
sealed record ArchiveTool(string Exe)
{
    const string Database="1Cv8.1CD";
    bool Seven=>Path.GetFileName(Exe).StartsWith("7",StringComparison.Ordinal);
    static string Format(string file)=>Path.GetExtension(file).Equals(".rar",StringComparison.OrdinalIgnoreCase)?"RAR":"7z";

    internal async Task Run(string[] args,Func<Stream,Task>? send=null,Func<Stream,Task>? receive=null,TimeSpan? idleLimit=null)
    {
        var info=new ProcessStartInfo(Exe){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Exe)!,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false)
        };
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Не удалось запустить "+Exe);
        using var finished=new CancellationTokenSource();
        var monitor=ArchiveWatch.Watch(process,idleLimit??TimeSpan.FromMinutes(15),finished.Token);
        var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            if(send==null)process.StandardInput.Close();
            var output=process.StandardOutput.BaseStream;
            if(send!=null)
            {
                var drain=output.CopyToAsync(Stream.Null);
                try {await send(process.StandardInput.BaseStream);}
                finally {process.StandardInput.Close();}
                await drain;
            }
            else if(receive!=null)await receive(output);
            else await output.CopyToAsync(Stream.Null);
            await process.WaitForExitAsync();
            await errors;
            if(process.ExitCode!=0)
            {
                string reason=send!=null?"Архив не создан. Проверьте свободное место и права записи.":
                    "Не удалось прочитать архив. Проверьте его целостность и отсутствие пароля.";
                throw new IOException($"{Path.GetFileName(Exe)} · код {process.ExitCode}. {reason}");
            }
        }
        finally
        {
            finished.Cancel();
            if(!process.HasExited)
            {
                try {process.Kill();}catch(InvalidOperationException){}
                await process.WaitForExitAsync();
            }
            if(await monitor)
                throw new IOException($"{Path.GetFileName(Exe)} не отвечает. Архиватор остановлен из-за отсутствия активности. Проверьте диск и доступность папки.");
        }
    }

    internal async Task<(string Name,long? Size)> Entry(string archive)
    {
        var args=Seven?new[]{"l","-slt","-ba","-sccUTF-8","-p-","--",archive}
            :["lb","-cfg-","-c-","-scfr","-p-",archive];
        string? member=null;
        long? size=null;
        await Run(args,receive:async output=>{
            using var reader=new StreamReader(output,Encoding.UTF8);
            bool selected=false;
            while(await reader.ReadLineAsync() is {} line)
            {
                if(Seven && !line.StartsWith("Path = ",StringComparison.Ordinal))
                {
                    if(!selected)continue;
                    if(line.StartsWith("Size = ") && long.TryParse(line[7..],out var length))size=length;
                    if(line=="Encrypted = +" || Regex.IsMatch(line,@"^(Symbolic|Hard|Copy) Link = \S"))
                        throw new InvalidDataException("Файл базы зашифрован или является ссылкой.");
                    continue;
                }
                string name=Seven?line[7..]:line;
                selected=Path.GetFileName(name).Equals(Database,StringComparison.OrdinalIgnoreCase);
                if(!selected)continue;
                if(member!=null)throw new InvalidDataException("В архиве несколько файлов 1Cv8.1CD. Выберите архив одной базы.");
                if(Path.IsPathRooted(name) || name.StartsWith('@') || name.StartsWith('-') ||
                   name.IndexOfAny(['*','?',':','"'])>=0 || name.Split('/','\\').Any(p=>p is "." or ".." or ""))
                    throw new InvalidDataException("Некорректный путь к файлу базы в архиве.");
                member=name;
            }
        });
        if(member==null || size<=0)throw new InvalidDataException("Не найден непустой файл 1Cv8.1CD в архиве.");
        return (member,size);
    }

    static async Task<byte[]> Transfer(Stream source,Stream destination,long? length,string stage,IProgress<BackupStep>? progress)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[1024*1024];
        long done=0;
        int percent=-1;
        progress?.Report(new(stage));
        int read;
        while((read=await source.ReadAsync(buffer))>0)
        {
            done+=read;
            if(done>length)throw new InvalidDataException("Объём данных превышает размер файла в архиве.");
            hash.AppendData(buffer,0,read);
            await destination.WriteAsync(buffer.AsMemory(0,read));
            if(length is >0)
            {
                int value=(int)(100d*done/length.Value);
                if(value!=percent)progress?.Report(new(stage,percent=value));
            }
        }
        if(done==0 || (length.HasValue && done!=length))throw new InvalidDataException("Архив пуст или прочитан не полностью.");
        return hash.GetHashAndReset();
    }

    async Task<byte[]> Unpack(string path,Stream target,long? expected,string stage,IProgress<BackupStep>? progress)
    {
        using var guard=File.OpenRead(path);
        byte[] header=new byte[7];
        guard.ReadExactly(header);
        if(Format(path)=="RAR" ? !header.AsSpan(0,6).SequenceEqual("Rar!\x1a\x07"u8) :
            !header.AsSpan(0,6).SequenceEqual(new byte[]{0x37,0x7a,0xbc,0xaf,0x27,0x1c}))
            throw new InvalidDataException("Содержимое архива не соответствует расширению.");
        var entry=await Entry(path);
        if(expected!=null && entry.Size!=null && expected!=entry.Size)
            throw new InvalidDataException("Размер архивной копии отличается от исходного.");
        string[] args=Seven?["x","-so","-bd","-spd","-ssc-","-p-","--",path,entry.Name]:
            ["p","-cfg-","-inul","-p-","-r-",path,entry.Name];
        byte[] result=[];
        await Run(args,receive:async input=>result=await Transfer(input,target,expected??entry.Size,stage,progress));
        return result;
    }

    internal static async Task Create(string folder,string path,IProgress<BackupStep>? progress,string? archiveExe=null)
    {
        string format=Format(path);
        var tool=archiveExe==null?ArchivePaths.Read().Resolve(format):new ArchiveTool(archiveExe);
        string[] args=tool.Seven?["a","-t7z","-mx=3","-mmt=2","-si"+Database,"-bd","-bso0","--",path]:
            ["a","-cfg-","-idq","-si"+Database,"-m3","-o-",path];
        long length;
        byte[] original=[];
        using(var db=IntegrityTarget.Exclusive(Path.Combine(folder,Database)))
        {
            length=db.Length;
            await tool.Run(args,send:async input=>original=await Transfer(db,input,length,"Архивация · "+format,progress));
        }
        var restored=await tool.Unpack(path,Stream.Null,length,"Проверка содержимого · "+format,progress);
        if(!original.SequenceEqual(restored))throw new InvalidDataException("Архив не прошёл проверку SHA-256 файла базы.");
    }

    internal static async Task Extract(string path,string folder,IProgress<BackupStep>? progress,ArchiveTool? reader=null)
    {
        if(Directory.EnumerateFileSystemEntries(folder).Any())throw new IOException("Для восстановления нужна пустая папка.");
        var tool=reader??ArchivePaths.Read().Resolve(Format(path),true);
        var temp=Path.Combine(folder,Guid.NewGuid()+".partial");
        try
        {
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await tool.Unpack(path,output,null,"Распаковка · "+Format(path),progress);
            File.Move(temp,Path.Combine(folder,Database));
        }
        finally {File.Delete(temp);}
    }
}
