namespace Starter;

sealed class ToolChangedException(string message):InvalidOperationException(message);

// Only the local profile may grant a background launch. The hash is checked
// again with a read-only handle kept open for the operation.
sealed record ToolApproval(string Exe,string Digest)
{
    static string Resolve(Base b,string format)=>format switch
    {
        "DT" or "CF"=>Launch.Resolve(b,true),
        "7z" or "RAR"=>ArchivePaths.Read().Resolve(format).Exe,
        _=>throw new InvalidDataException("Неизвестная программа резервного копирования.")
    };

    public static ToolApproval Capture(Base b,string format="DT")
    {
        var path=Resolve(b,format);
        using var input=File.OpenRead(path);
        return new(input.Name,Convert.ToHexString(SHA256.HashData(input)));
    }

    public bool Confirm(string action)=>Ask($"{action}\n\n{Exe}\n\nПри смене пути или файла разрешение потребуется заново.",
        "Разрешить","Фоновый запуск");

    public FileStream Open(Base b,string format="DT")
    {
        var path=Resolve(b,format);
        if(!string.Equals(path,Exe,StringComparison.OrdinalIgnoreCase))
            throw new ToolChangedException("Изменился путь программы. Подтвердите фоновый запуск заново.");
        var input=File.OpenRead(path);
        try
        {
            if(Convert.ToHexString(SHA256.HashData(input))!=Digest)
                throw new ToolChangedException("Изменился файл программы. Подтвердите фоновый запуск заново.");
            return input;
        }
        catch {input.Dispose();throw;}
    }
}
