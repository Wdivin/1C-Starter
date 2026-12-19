namespace Starter;

public partial class Main
{
    internal static void MoveBase(Library data,Guid id,string destination)
    {
        var b=data.Bases.Single(x=>x.Id==id);
        if(destination.Length>0 && !data.Groups.Concat(data.Bases.Select(x=>x.Group)).Any(g=>
            g.Equals(destination,StringComparison.OrdinalIgnoreCase) || g.StartsWith(destination+"\\",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Группа больше не существует.");
        if(b.Group!="" && !data.Groups.Contains(b.Group,StringComparer.OrdinalIgnoreCase))
            data.Groups.Add(b.Group);
        b.Group=destination;
    }

    internal void MoveInTree(Guid id,string destination)
    {
        if(list.Bases.Single(x=>x.Id==id).Group.Equals(destination,StringComparison.OrdinalIgnoreCase))return;
        closed.Remove(destination);
        Commit(data=>MoveBase(data,id,destination),id);
    }

    Action? cancelMove;

    void InitMoving()
    {
        Guid? pressed=null;
        Point origin=default;
        ListViewItem? highlight=null;
        long lastScroll=0;
        var idle=RootDrop.Background;
        var active=ColorOf("#CBE8FA");
        void Mark(ListViewItem? row,bool root=false)
        {
            if(highlight!=null)highlight.Tag=null;
            highlight=row;
            if(row!=null)row.Tag="Drop";
            RootDrop.Background=root?active:idle;
        }
        void ResetMove()
        {
            pressed=null;
            cancelMove=null;
            Mark(null);
            RootDrop.Visibility=Visibility.Collapsed;
            Bases.ClearValue(CursorProperty);
            if(Bases.IsMouseCaptured)Bases.ReleaseMouseCapture();
            ShowAddress();
        }
        bool Moved(Point p)=>Math.Abs(p.X-origin.X)>=SystemParameters.MinimumHorizontalDragDistance ||
                            Math.Abs(p.Y-origin.Y)>=SystemParameters.MinimumVerticalDragDistance;

        string? Destination(Point p,bool scrolling)
        {
            bool inside=p.X>=0 && p.X<Bases.ActualWidth && p.Y>=0 && p.Y<Bases.ActualHeight;
            bool root=inside && p.Y<29;
            var hit=inside && !root?VisualTreeHelper.HitTest(Bases,p)?.VisualHit:null;
            var row=hit==null?null:ItemsControl.ContainerFromElement(Bases,hit) as ListViewItem;
            string? group=root?"":row?.Content is Entry {Item:null} g?g.Group:null;
            if(group!=null && Picked().All(b=>b.Group.Equals(group,StringComparison.OrdinalIgnoreCase)))group=null;
            Mark(group!=null?row:null,root && group!=null);
            if(scrolling && row!=null && Environment.TickCount64-lastScroll>220)
            {
                int step=p.Y<42?-1:p.Y>Bases.ActualHeight-19?1:0;
                int index=Bases.ItemContainerGenerator.IndexFromContainer(row)+step;
                if(step!=0 && index>=0 && index<Bases.Items.Count)
                {
                    lastScroll=Environment.TickCount64;
                    Mark(null);
                    Bases.ScrollIntoView(Bases.Items[index]);
                }
            }
            return group;
        }

        // Keep selection on the source instead of allowing ListView to select rows under the pointer.
        Bases.PreviewMouseDown+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left || e.ClickCount!=1 ||
                AtRow(e) is not {Content:Entry {Item:{} b} entry} row)return;
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                SelectRange(entry,ctrl);
                row.Focus();e.Handled=true;return;
            }
            rangeStart=b.Id;
            if(ctrl)
            {
                row.IsSelected=!row.IsSelected;
                row.Focus();e.Handled=true;return;
            }
            if(tab!=0 || !string.IsNullOrWhiteSpace(Search.Text))return;
            origin=e.GetPosition(Bases);
            if(!row.IsSelected)Bases.SelectedItem=entry;
            row.Focus();
            if(!Bases.CaptureMouse())return;
            pressed=b.Id;
            cancelMove=ResetMove;
            e.Handled=true;
        };
        Bases.LostMouseCapture+=(_,_)=>{if(pressed!=null)ResetMove();};
        Bases.PreviewMouseMove+=(_,e)=>{
            if(pressed==null)return;
            if(e.LeftButton!=MouseButtonState.Pressed){ResetMove();return;}
            var point=e.GetPosition(Bases);
            if(!Moved(point) && RootDrop.Visibility!=Visibility.Visible)return;
            RootDrop.Visibility=Visibility.Visible;
            var dest=Destination(point,true);
            Bases.Cursor=dest==null?Cursors.No:Cursors.SizeAll;
            Status.Text=dest==null?"Перетащите на группу или в верхнюю полосу списка":
                "Перенести в "+(dest==""?"корень списка":"«"+dest+"»");
            e.Handled=true;
        };
        Bases.PreviewMouseUp+=(_,e)=>{
            if(pressed is not Guid id || e.ChangedButton!=MouseButton.Left)return;
            e.Handled=true;
            var point=e.GetPosition(Bases);
            string? destination=Moved(point)?Destination(point,false):null;
            ResetMove();
            if(destination!=null && Multiple)Run(()=>MoveMany(Picked(),destination));
            else if(destination!=null && Selected?.Id==id)Run(()=>MoveInTree(id,destination));
            else if(!Moved(point) && Multiple)SetSelection([id]);
        };
    }
}
