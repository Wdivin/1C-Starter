namespace Starter;

static class PasswordChange
{
    internal static Library Save(Library current,string previous,string next)
    {
        var draft=Vault.Rekey(current,previous,next);
        // The session lock excludes other starter instances. Keep the previous
        // local permissions in memory until the list has been atomically replaced.
        var originals=new Dictionary<string,string>();
        void Revoke(string path,string replacement)
        {
            if(!File.Exists(path))return;
            var old=File.ReadAllText(path);
            if(old==replacement)return;
            Atomic(path,replacement);
            originals.Add(path,old);
        }
        try
        {
            var jobs=Schedules.Jobs();
            if(jobs.Any(j=>j.Grant!=null))
                Revoke(Schedules.Book,JsonSerializer.Serialize(jobs.Select(j=>j.Grant==null?j:
                    j with {Binding="",Tool=null,Grant=null}),Json));
            Revoke(ConfigCache.ApprovalFile,"{}");
            Store.Save(draft,true,reason:"До смены мастер-пароля");
        }
        catch(Exception error)
        {
            bool restored=true;
            foreach(var (path,text) in originals)
            {
                try {Atomic(path,text);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){restored=false;}
            }
            if(!restored)throw new IOException("Пароль не изменён. Проверьте разрешения фоновых заданий.",error);
            throw;
        }
        return draft;
    }
}

public partial class Main
{
    internal void ChangePassword()
    {
        if(list.Check=="")
        {
            Tell("Сначала сохраните пользователя базы через F2 → Аутентификация. Стартер предложит создать мастер-пароль.");
            return;
        }
        var current=new PasswordBox();
        var next=new PasswordBox();
        var repeat=new PasswordBox();
        current.Loaded+=(_,_)=>current.Focus();
        var panel=Stack(Header("Переносимое хранилище"),
            Field("Текущий пароль",current),Field("Новый пароль",next),Field("Повторите новый",repeat),
            Label("Минимум 8 символов. Все сохранённые профили будут проверены и зашифрованы заново."),
            Label("Для старых снимков сохраните прежний пароль. Разрешения на автоматический вход и фоновую проверку потребуется выдать заново."));
        try
        {
            if(!Dialog("Смена мастер-пароля",panel,()=>{
                if(scheduledKey!=null || checking.Count!=0 || busy)
                    throw new InvalidOperationException("Дождитесь завершения фоновых операций.");
                if(next.Password!=repeat.Password)throw new InvalidDataException("Новые пароли не совпадают.");
                try {list=PasswordChange.Save(list,current.Password,next.Password);}
                finally {configs.ReloadApprovals();}
                vault.Dispose();
            },"Сменить пароль",510))return;
            Refresh();
            Tell("Мастер-пароль изменён. Хранилище заблокировано. Предыдущий список сохранён в папке снимков.");
        }
        finally {current.Clear();next.Clear();repeat.Clear();}
    }
}
