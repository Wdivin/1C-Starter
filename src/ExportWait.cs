namespace Starter;

sealed class ExportCancelledException():OperationCanceledException(
    "Выгрузка отменена. На освобождение базы серверу 1С может понадобиться время.");

// A request belongs to just one export. A late confirmation cannot stop the next phase.
sealed class ExportWait
{
    readonly TaskCompletionSource<bool> decision=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Active=>!decision.Task.IsCompleted;
    public bool RequestStop()=>decision.TrySetResult(true);

    internal static string Size(string output)
    {
        try
        {
            var file=new FileInfo(output);
            if(file.Exists && file.Length>0)return "Записано "+Cache.Format(file.Length);
            return "Данные ещё не записаны. Подготовка большой базы может занять несколько минут.";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            return "Размер файла пока недоступен.";
        }
    }

    public async Task Wait(Process process,string output,IProgress<BackupStep> progress)
    {
        var exit=process.WaitForExitAsync();
        var format=Path.GetExtension(output).TrimStart('.').ToUpperInvariant();
        string title=$"Выгрузка {format} · Конфигуратор · PID {process.Id}";
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(10));
        Task<string>? size=null;
        try
        {
            progress.Report(new(title+"\nОжидание данных от 1С…",Export:this));
            while(!exit.IsCompleted && Active)
            {
                // A slow share must not prevent observing exit or accepting a stop request.
                size??=Task.Run(()=>Size(output));
                var tick=timer.WaitForNextTickAsync().AsTask();
                if(await Task.WhenAny(exit,decision.Task,tick)!=tick)break;
                if(size.IsCompletedSuccessfully)
                {
                    progress.Report(new(title+"\n"+size.Result,Export:this));
                    size=null;
                }
            }
            decision.TrySetResult(false);
            if(await decision.Task)
            {
                progress.Report(new("Остановка выгрузки "+format+"…"));
                try { if(!process.HasExited)process.Kill(); }
                catch(InvalidOperationException) when(process.HasExited) { }
                catch(System.ComponentModel.Win32Exception)
                {
                    progress.Report(new("Не удалось остановить процесс. Ожидаем завершения 1С…"));
                }
                await exit;
                throw new ExportCancelledException();
            }
            await exit;
        }
        finally {decision.TrySetResult(false);}
    }
}
