using System.Text.Json.Serialization;

namespace Starter;

[JsonConverter(typeof(JsonStringEnumConverter<BaseKind>))]
public enum BaseKind { Unspecified, Production, Test }

static class Protection
{
    public static string Title(this BaseKind kind)=>kind switch
    {
        BaseKind.Production=>"Рабочая",
        BaseKind.Test=>"Тестовая",
        _=>"Не задано"
    };
    public static ComboBox Selector(BaseKind kind)
    {
        var c=Combo(Enum.GetValues<BaseKind>().Select(k=>k.Title()),kind.Title());
        c.ToolTip="Рабочее подключение защищено от замены данных, исправления файла и удаления записи в стартере.";
        return c;
    }
    public static HashSet<string> ProtectedKeys(Library list)=>list.Bases
        .Where(b=>b.Kind==BaseKind.Production).Select(b=>b.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static BaseKind Effective(this Base b,HashSet<string> keys)=>
        b.Kind==BaseKind.Production || (keys.Count>0 && keys.Contains(b.Key)) ? BaseKind.Production:b.Kind;

    public static string Location(this Base b)=>b.IsFile?Full(b.Folder):b.Address;

    public static List<string> Changes(Library before,Library after)
    {
        var changes=new List<string>();
        var next=after.Bases.ToDictionary(x=>x.Id);
        foreach(var b in before.Bases.Where(b=>b.Kind==BaseKind.Production))
        {
            var subject=$"«{b.Name}»\n{b.Location()}";
            if(!next.TryGetValue(b.Id,out var replacement))
            {
                changes.Add(subject+"\nЗапись исчезнет из списка.");
                continue;
            }
            var diff=new List<string>();
            if(!b.Key.Equals(replacement.Key,StringComparison.OrdinalIgnoreCase))
                diff.Add("Новое подключение: "+replacement.Location());
            if(replacement.Kind!=BaseKind.Production)diff.Add("Снимается метка «Рабочая».");
            if(diff.Count!=0)changes.Add(subject+"\n"+string.Join("\n",diff));
        }
        return changes;
    }

    public static bool AllowChanges(Library current,Library proposed)
    {
        var changes=Changes(current,proposed);
        return changes.Count==0 || Confirm("Изменить защищённые записи",string.Join("\n\n",changes));
    }

    public static bool Allow(Library list,Base b,string action)
    {
        if(b.Effective(ProtectedKeys(list))!=BaseKind.Production)return true;
        var reason=b.Kind==BaseKind.Production?"":"\nЭто подключение отмечено как рабочее в другом профиле.";
        return Confirm(action,$"«{b.Name}»\n{b.Location()}{reason}");
    }

    internal static bool Confirm(string action,string details)
    {
        var check=Check("Разрешить только эту операцию");
        var info=Label(details);
        var title=Header(action);
        title.TextWrapping=TextWrapping.Wrap;
        return Dialog("Защита рабочей базы",Stack(title,new ScrollViewer{Content=info,MaxHeight=230,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto},check),()=>{
            if(check.IsChecked!=true)throw new OperationCanceledException();
        },"Продолжить",540,permission:check);
    }
}
