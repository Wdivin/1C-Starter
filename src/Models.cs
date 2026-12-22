namespace Starter;

public class Login
{
    public string Name { get; set; } = "";
    public string Password { get; set; } = "";
}
public class UserProfile
{
    public string Label { get; set; } = "";
    public bool Windows { get; set; }
    public PasswordHint Pending { get; set; }
    public Login Enterprise { get; set; } = new();
    public Login Designer { get; set; } = new();
    public Login Repository { get; set; } = new();

    internal IEnumerable<Login> Logins=>[Enterprise,Designer,Repository];
    internal bool Empty=>!Windows && Label=="" && Logins.All(x=>x.Name=="" && x.Password=="");
    internal string Caption=>Label!=""?Label:Windows?"Windows":
        Logins.FirstOrDefault(x=>x.Name!="")?.Name??"Вход через 1С";
    internal void Validate()
    {
        if(Logins.Any(x=>x.Password!="" && string.IsNullOrWhiteSpace(x.Name)))
            throw new InvalidDataException($"«{Caption}» — укажите логин для введённого пароля.");
    }
}

// Preserve the 0.5.2 JSON fields for the default account. All profiles are inside Cipher.
public sealed class Accounts : UserProfile
{
    public List<UserProfile> Others { get; set; } = [];

    internal List<UserProfile> Profiles()
    {
        var profiles=new List<UserProfile>{new(){Label=Label,Windows=Windows,Pending=Pending,
            Enterprise=Enterprise,Designer=Designer,Repository=Repository}};
        profiles.AddRange(Others);
        return profiles;
    }

    internal static Accounts Pack(IReadOnlyList<UserProfile> profiles,int primary)
    {
        var user=profiles[primary];
        return new Accounts{Label=user.Label,Windows=user.Windows,Pending=user.Pending,
            Enterprise=user.Enterprise,Designer=user.Designer,Repository=user.Repository,
            Others=profiles.Where((_,i)=>i!=primary).ToList()};
    }

    internal static ProcessStartInfo StartAs(Base b,UserProfile profile,bool designer)
    {
        var session=Clone(b);
        session.WindowsAuth=profile.Windows;
        return Launch.Build(session,Pack([profile],0),designer);
    }

    internal void SaveTo(Base b,Vault vault)
    {
        // Re-sealing identical data would invalidate the Windows permission tied to Cipher.
        if(b.Cipher!=null && JsonSerializer.Serialize(vault.Open(b))==JsonSerializer.Serialize(this))return;
        b.WindowsAuth=Windows;
        b.PasswordsToEnter=Pending;
        vault.Seal(b,this);
    }
}
public class Base
{
    public BaseKind Kind { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Server { get; set; } = "";
    public string Catalog { get; set; } = "";
    public bool Remote { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WebUrl {get;set;}
    internal bool IsWeb=>WebUrl!=null;
    internal bool IsFile=>!Remote && !IsWeb;
    internal bool Browser=>IsWeb && Client==WebPublication.Browser;
    internal bool UseBrowser(bool alternate)=>IsWeb && Browser!=alternate;
    internal string ActionTitle(bool alternate)=>IsWeb?(UseBrowser(alternate)?WebPublication.Browser:WebPublication.Thin):
        alternate?"Конфигуратор":"1С:Предприятие";
    internal string IconTitle=>IsWeb?"Веб-публикация":Remote?"Серверная база":"Файловая база";
    internal void RequireDirect()
    {
        if(IsWeb)throw new InvalidOperationException(WebPublication.Unsupported);
    }
    public string Version { get; set; } = "8.3";
    public string Platform { get; set; } = "";
    public string Bits { get; set; } = "Авто";
    public string Client { get; set; } = "Авто";
    public string Options { get; set; } = "";
    public string Processing { get; set; } = "";
    public string Description { get; set; } = "";
    public string Config { get; set; } = "";
    public string Release { get; set; } = "";
    public bool InheritedConfiguration { get; set; }
    public string Repository { get; set; } = "";
    public string? Cipher { get; set; }
    public PasswordHint PasswordsToEnter { get; set; }
    public bool FromCommonList { get; set; }
    public bool WindowsAuth { get; set; }
    public bool Favorite { get; set; }
    public bool OpenDesigner { get; set; }
    public DateTime? LastUsed { get; set; }
    public string BackupDir { get; set; } = "Backups";
    public string Prefix { get; set; } = "";
    public string Format { get; set; } = "DT";
    public List<BackupPlan> BackupPlans { get; set; } = [];
    public Guid? SelectedPlan { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Address => WebUrl??(Remote ? Server + "\\" + Catalog : Folder);
    internal string Key => IsWeb?WebPublication.Key(WebUrl!):Remote ? "S:" + Address.Trim() : "F:" + Path.TrimEndingDirectorySeparator(Full(Folder));
    internal void Validate()
    {
        if(Group==null || Version==null || Platform==null || Bits==null || Client==null ||
            Folder==null || Server==null || Catalog==null || Description==null || Config==null ||
            Release==null || Processing==null || Options==null || Repository==null ||
            BackupDir==null || Prefix==null || Format==null || BackupPlans==null ||
            BackupPlans.Any(p=>p==null || p.Id==Guid.Empty || p.Name==null || p.Format==null ||
                p.Template==null || p.Prefix==null || p.Folders==null || p.Folders.Any(x=>x==null)) ||
            BackupPlans.Select(p=>p.Id).Distinct().Count()!=BackupPlans.Count)
            throw new InvalidDataException("Повреждены свойства базы или сценарии копирования.");
        if(!Enum.IsDefined(Kind))throw new InvalidDataException("Неизвестное назначение базы.");
        if(IsWeb)
        {
            if(Remote || Folder!="" || Server!="" || Catalog!="")throw new InvalidDataException("Для веб-публикации укажите только её адрес.");
            _=WebPublication.Parse(WebUrl!);
        }
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || !IsWeb && (Remote ?
            string.IsNullOrWhiteSpace(Server) || string.IsNullOrWhiteSpace(Catalog) : string.IsNullOrWhiteSpace(Folder)))
            throw new InvalidDataException("Укажите наименование и заполните раздел «Подключение».");
        if (!Regex.IsMatch(Version, @"^8\.(3|5)(\.\d+){0,2}$"))
            throw new InvalidDataException("Укажите ветку 8.3, 8.5 или номер релиза, например 8.5.1.1150.");
        if (IsFile) _ = Full(Folder);
        Launch.Parse(Options);
    }
}
public class Library
{
    public int Schema { get; set; } = 1;
    public List<Base> Bases { get; set; } = [];
    public List<string> Groups { get; set; } = [];
    public List<string> TreeOrder { get; set; } = [];
    public List<string> CollapsedGroups { get; set; } = [];
    public bool FavoritesCollapsed { get; set; }
    public bool AutoSave { get; set; } = true;
    public string Salt { get; set; } = "";
    public string Check { get; set; } = "";
    internal void Validate()
    {
        if (Schema != 1 || Bases == null || Groups == null || TreeOrder==null || TreeOrder.Any(string.IsNullOrEmpty) || Salt==null || Check==null ||
            CollapsedGroups==null || CollapsedGroups.Any(string.IsNullOrEmpty) ||
            Groups.Any(g=>g==null) || Bases.Any(b=>b==null) || Bases.Select(x=>x.Id).Distinct().Count() != Bases.Count)
            throw new InvalidDataException("Неверный формат списка или повтор идентификаторов.");
        foreach (var b in Bases) b.Validate();
        if (Bases.Any(x => x.Cipher != null) && (Check.Length == 0 || Salt.Length == 0))
            throw new InvalidDataException("Повреждён заголовок хранилища.");
        try
        {
            if((Check!="" || Salt!="") && (Convert.FromBase64String(Salt).Length!=16 ||
                Convert.FromBase64String(Check).Length<28) ||
                Bases.Any(x=>x.Cipher!=null && Convert.FromBase64String(x.Cipher).Length<28))
                throw new InvalidDataException("Повреждены данные хранилища паролей.");
        }
        catch(FormatException ex){throw new InvalidDataException("Неверный формат хранилища паролей.",ex);}
    }
}
static class Store
{
    public static string FileName => Full(@"Data\list.json");
    public static Library Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        if (doc.RootElement.ValueKind!=JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("Bases",out _) || !doc.RootElement.TryGetProperty("Schema",out _))
            throw new InvalidDataException("Выберите сохранение списка стартера.");
        var list = doc.Deserialize<Library>()!;
        list.Validate();
        return list;
    }
    public static string Snapshot(string label) => Path.Combine(Snapshots, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff} {label} {Guid.NewGuid().ToString("N")[..5]}.json");
    public static void Save(Library list, bool force = false, bool historyOnly = false,string? reason=null)
    {
        list.Validate();
        string content = JsonSerializer.Serialize(list, Json);
        if (File.Exists(FileName) && (force || (list.AutoSave && !historyOnly)))
        {
            string old = File.ReadAllText(FileName);
            if (content == old) return;
            Atomic(Snapshot(reason??(force ? "Перед восстановлением" : "Авто")), old);
        }
        Atomic(FileName, content);
        if (!historyOnly && Directory.Exists(Snapshots))
        {
            try
            {
                foreach (var f in Directory.GetFiles(Snapshots, "* Авто *.json").OrderDescending().Skip(50))
                    if (Regex.IsMatch(Path.GetFileName(f), @"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d-\d{3} Авто [a-f0-9]{5}\.json$"))
                        File.Delete(f);
            }
            catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

sealed class Vault : IDisposable
{
    byte[]? key;
    public bool Locked => key == null;
    public void Unlock(Library list, string password)
    {
        if (password.Length < 1) throw new InvalidOperationException("Введите мастер-пароль.");
        bool create = list.Check == "";
        byte[] salt = create ? RandomNumberGenerator.GetBytes(16) : Convert.FromBase64String(list.Salt);
        byte[] candidate = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);
        try
        {
            if (create)
            {
                list.Salt = Convert.ToBase64String(salt);
                list.Check = Encrypt(candidate, Guid.Empty, "Starter");
            }
            else if (Decrypt(candidate, Guid.Empty, list.Check) != "Starter") throw new CryptographicException();
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(candidate);
            throw new InvalidDataException("Неверный мастер-пароль или повреждено хранилище.");
        }
        Dispose();
        key = candidate;
    }
    static string Encrypt(byte[] secret, Guid id, string text)
    {
        byte[] plain = Encoding.UTF8.GetBytes(text);
        var data = new byte[28+plain.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0,12));
        using var aes = new AesGcm(secret,16);
        aes.Encrypt(data.AsSpan(0,12),plain,data.AsSpan(28),data.AsSpan(12,16),id.ToByteArray());
        CryptographicOperations.ZeroMemory(plain);
        return Convert.ToBase64String(data);
    }
    static string Decrypt(byte[] secret, Guid id, string text)
    {
        var data = Convert.FromBase64String(text);
        byte[] plain = new byte[data.Length-28];
        using var aes = new AesGcm(secret,16);
        aes.Decrypt(data.AsSpan(0,12),data.AsSpan(28),data.AsSpan(12,16),plain,id.ToByteArray());
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public Accounts Open(Base b)
    {
        if(b.Cipher!=null && Locked)throw new InvalidOperationException("Откройте хранилище паролей.");
        var active=b.Cipher==null?new Accounts():JsonSerializer.Deserialize<Accounts>(Decrypt(key!,b.Id,b.Cipher));
        if(active?.Others==null || active.Others.Prepend(active).Any(p=>p==null || p.Label==null ||
            p.Logins.Any(l=>l==null || l.Name==null || l.Password==null)))
            throw new InvalidDataException("Повреждены сохранённые профили базы.");
        active.Windows=b.WindowsAuth;
        active.Pending=b.PasswordsToEnter;
        return active;
    }
    public void Seal(Base b, Accounts a) => b.Cipher = Encrypt(key!, b.Id, JsonSerializer.Serialize(a));
    internal static Library Rekey(Library current,string password,string replacement)
    {
        if(current.Check=="")throw new InvalidOperationException("Хранилище ещё не создано.");
        if(replacement.Length<8 || replacement==password)
            throw new InvalidDataException("Новый пароль должен отличаться от текущего и содержать не менее 8 символов.");
        current.Validate();
        using var before=new Vault();
        before.Unlock(current,password);
        var draft=Clone(current);
        draft.Salt=draft.Check="";
        using var after=new Vault();
        after.Unlock(draft,replacement);
        foreach(var b in draft.Bases.Where(b=>b.Cipher!=null))
        {
            try
            {
                var accounts=before.Open(b);
                after.Seal(b,accounts);
                if(JsonSerializer.Serialize(after.Open(b))!=JsonSerializer.Serialize(accounts))
                    throw new InvalidDataException("Проверка профиля не пройдена.");
            }
            catch(Exception ex) when(ex is CryptographicException or InvalidDataException or JsonException)
            {
                throw new InvalidDataException($"Не удалось проверить профили «{b.Name}». Пароль не изменён.",ex);
            }
        }
        draft.Validate();
        return draft;
    }
    public void Dispose() { if (key != null) CryptographicOperations.ZeroMemory(key); key = null; }
}
