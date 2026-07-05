using System;
using System.Collections.ObjectModel;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 色轮状态管理
/// · 维护 7 个功能项列表及当前选中索引
/// · 提供选中项变化的回调通知
/// </summary>
public class ColorWheelViewModel
{
    /// <summary>色轮功能项列表（7 个，均匀分布）</summary>
    public ObservableCollection<ColorWheelItem> Items { get; } = new();

    /// <summary>当前选中索引（0~6）</summary>
    public int SelectedIndex { get; private set; }

    /// <summary>当前选中项变化事件</summary>
    public event Action<ColorWheelItem?>? SelectionChanged;

    /// <summary>每项之间的角度间隔（V47 蜂窝版不再按角度排列，保留兼容）</summary>
    public const double AngleStep = 360.0 / 13;

    public ColorWheelViewModel()
    {
        InitializeItems();
    }

    /// <summary>
    /// 初始化 13 个功能项（V47：全部平铺到蜂窝选择界面，不再分类）
    /// · 原 4 个一级入口 + 工具箱 6 子项 + 安全中心 3 子项 + 未暴露 2 项 = 14
    /// · 取消"工具箱/安全中心"中间层，所有功能直达
    /// · AI 功能下线后色轮保留 13 项
    /// </summary>
    private void InitializeItems()
    {
        // V47：13 个功能全部平铺（按重要性排列：首页→常用工具→安全→其他→设置）
        var definitions = new (string title, string key)[]
        {
            ("首页",       "home"),
            ("计算器",     "calculator"),
            ("翻译",       "translator"),
            ("系统监控",   "monitor"),
            ("桌面分区",   "fence"),
            ("附属岛",     "subisland"),
            ("广告拦截",   "adblocker"),
            ("磁盘清理",   "diskcleanup"),
            ("端口扫描",   "portscan"),
            ("安全中心",   "security"),
            ("日历",       "calendar"),
            ("小组件",     "widgets"),
            ("设置",       "settings"),
        };

        for (int i = 0; i < definitions.Length; i++)
        {
            // 沿青色(#00D4FF)→紫色(#7B2FBE)渐变插值取色
            var t = definitions.Length > 1 ? i / (double)(definitions.Length - 1) : 0;
            var r = (byte)(0x00 + (0x7B - 0x00) * t);
            var g = (byte)(0xD4 + (0x2F - 0xD4) * t);
            var b = (byte)(0xFF + (0xBE - 0xFF) * t);

            Items.Add(new ColorWheelItem
            {
                Title = definitions[i].title,
                PageKey = definitions[i].key,
                IconPath = AppIcons.GetPath(definitions[i].key),
                AccentColor = Color.FromRgb(r, g, b),
                Angle = i * AngleStep,
            });
        }
    }

    /// <summary>设置选中索引（带循环），并触发事件</summary>
    public void SetSelected(int index)
    {
        var count = Items.Count;
        if (count == 0) return;
        // 循环索引到 [0, count)
        index = ((index % count) + count) % count;
        if (index == SelectedIndex && Items.Count > 0) return;
        SelectedIndex = index;
        SelectionChanged?.Invoke(index < Items.Count ? Items[index] : null);
    }

    /// <summary>滚轮向上旋转：选中上一项</summary>
    public void RotateUp()
    {
        SetSelected(SelectedIndex - 1);
    }

    /// <summary>滚轮向下旋转：选中下一项</summary>
    public void RotateDown()
    {
        SetSelected(SelectedIndex + 1);
    }

    /// <summary>根据页面键设置选中项</summary>
    public void SetSelectedByKey(string pageKey)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].PageKey == pageKey)
            {
                SetSelected(i);
                return;
            }
        }
    }

    /// <summary>获取当前选中项</summary>
    public ColorWheelItem? SelectedItem =>
        SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;
}
