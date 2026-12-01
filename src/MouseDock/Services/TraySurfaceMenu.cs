using System;
using Forms = System.Windows.Forms;

namespace MouseDock.Services;

internal sealed class TraySurfaceMenu : TraySubmenuItem
{
    internal TraySurfaceMenu(Action<string> select) : base("显示方式")
    {
        DropDownDirection = Forms.ToolStripDropDownDirection.Right;
        var popup = (Forms.ToolStripDropDownMenu)DropDown;
        popup.ShowImageMargin = false;
        popup.ShowCheckMargin = true;

        Add("dock", "卡片窗");
        Add("mini", "迷你窗");
        Add("icon", "悬浮图标");
        Add("taskbar", "任务栏");
        Add("edge", "屏幕右侧");
        Add("pet", "桌宠");

        void Add(string mode, string label)
        {
            var choice = new Forms.ToolStripMenuItem(label) { Tag = mode };
            choice.Click += (_, _) => select(mode);
            DropDownItems.Add(choice);
        }
    }

    internal void RefreshSelection(string mode)
    {
        foreach (Forms.ToolStripMenuItem choice in DropDownItems)
            choice.Checked = Equals(choice.Tag, mode);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        ShowDropDown();
    }
}
