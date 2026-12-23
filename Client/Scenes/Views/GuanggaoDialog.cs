using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 活动栏（登录时由服务端自动下发的公告栏）。
    /// 兼容两种模式：
    /// 1) 纯文本：Config.活动栏内容 每行一条；
    /// 2) 结构化多活动条目：每个条目一个标签页，带可选图标与起止时间（时间过滤在服务端完成）。
    /// 条目为空时自动回落到纯文本模式。
    /// </summary>
    public sealed class GuanggaoDialog : DXWindow
    {
        #region Properties

        private DXTabControl TabControl;
        public DXLabel ContentLabel;

        /// <summary>当前已挂载的活动标签页（不含标签按钮）。</summary>
        private readonly List<DXTab> ItemTabs = new List<DXTab>();

        public override WindowType Type => WindowType.GuanggaoBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        #endregion

        public GuanggaoDialog()
        {
            HasTitle = true;
            SetClientSize(new Size(420, 300));
            Opacity = 0.75F;
            TitleLabel.Text = "公告栏";

            TabControl = new DXTabControl
            {
                Parent = this,
                Location = ClientArea.Location,
                Size = ClientArea.Size,
            };

            ContentLabel = new DXLabel
            {
                Parent = TabControl,
                Location = new Point(10, 10),
                AutoSize = false,
                DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix,
                ForeColour = Color.White,
            };

            Relayout();
        }

        #region 活动条目标签页

        /// <summary>
        /// 按结构化条目渲染多个活动标签页。条目列表为空（或全部被禁用）时回落纯文本模式。
        /// 必须在 SetFont / SetContent 之后调用，条目标签会继承当前字体与颜色。
        /// </summary>
        public void SetItems(List<HuodonglanItem> items)
        {
            ClearItemTabs();

            if (items != null)
            {
                foreach (HuodonglanItem item in items)
                {
                    if (item == null || !item.Qiyong) continue;

                    DXTab tab = BuildItemTab(item, ItemTabs.Count);

                    if (tab != null) ItemTabs.Add(tab);
                }
            }

            if (ItemTabs.Count == 0)
            {
                // 没有可显示的活动条目 → 回落纯文本模式
                ContentLabel.Visible = true;
                Relayout();
                return;
            }

            ContentLabel.Visible = false;

            TabControl.SelectedTab = ItemTabs[0];

            for (int i = 0; i < ItemTabs.Count; i++)
                ApplyTabColorStyle(ItemTabs[i], i);

            Relayout();
        }

        /// <summary>倒序销毁已有标签页（Dispose 会自动从 TabControl.Controls 移除并重选当前页）。</summary>
        private void ClearItemTabs()
        {
            for (int i = ItemTabs.Count - 1; i >= 0; i--)
            {
                DXTab tab = ItemTabs[i];

                ItemTabs.RemoveAt(i);

                if (tab != null && !tab.IsDisposed)
                    tab.Dispose();
            }

            ItemTabs.Clear();
        }

        private DXTab BuildItemTab(HuodonglanItem item, int tabIndex)
        {
            if (TabControl == null || TabControl.IsDisposed) return null;

            DXTab tab = new DXTab
            {
                Parent = TabControl,
                Border = true,
            };

            ApplyTabColorStyle(tab, tabIndex);

            tab.TabButton.Label.Text = string.IsNullOrEmpty(item.Biaoti) ? "活动" : item.Biaoti;

            if (TryGetTabColorStyle(tabIndex, out _, out _, out _))
                tab.SelectedChanged += (o, e) => ApplyTabColorStyle(tab, tabIndex);

            DXControl icon = CreateItemIcon(tab, item);

            DXLabel label = new DXLabel
            {
                Parent = tab,
                AutoSize = false,
                DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix,
                // 每个标签页独占一份 Font：DXLabel.Dispose 会释放自己的 Font，
                // 直接复用 ContentLabel.Font 会在销毁标签页时把纯文本模式的字体一起释放。
                Font = CreateFont(ContentLabel.Font),
                ForeColour = ContentLabel.ForeColour,
                Outline = ContentLabel.Outline,
                Text = NormalizeNewlines(item.Neirong),
            };

            tab.Tag = new ItemTabParts { Icon = icon, Label = label };

            LayoutItemTab(tab);

            return tab;
        }

        private static bool TryGetTabColorStyle(int tabIndex, out Color backColour, out Color foreColour, out Color inactiveBorderColour)
        {
            switch (tabIndex)
            {
                case 1: // 第二栏：黄底紫色字
                    backColour = Color.Yellow;
                    foreColour = Color.Purple;
                    inactiveBorderColour = Color.FromArgb(180, 150, 0);
                    return true;

                case 2: // 第三栏：绿底红色字
                    backColour = Color.Green;
                    foreColour = Color.Red;
                    inactiveBorderColour = Color.DarkGreen;
                    return true;

                default:
                    backColour = Color.Empty;
                    foreColour = Color.Empty;
                    inactiveBorderColour = Color.Empty;
                    return false;
            }
        }

        private static void ApplyTabColorStyle(DXTab tab, int tabIndex)
        {
            if (tab == null || tab.IsDisposed || tab.TabButton == null || tab.TabButton.IsDisposed) return;
            if (!TryGetTabColorStyle(tabIndex, out Color backColour, out Color foreColour, out Color inactiveBorderColour)) return;

            DXButton button = tab.TabButton;
            button.UseSolidBackground = true;
            button.DrawTexture = true;
            button.BackColour = backColour;
            button.ForeColour = Color.White;
            button.Border = true;
            button.BorderColour = tab.Selected ? Color.White : inactiveBorderColour;
            button.Opacity = 1F;

            if (button.Label != null && !button.Label.IsDisposed)
            {
                button.Label.Outline = false;
                button.Label.ForeColour = foreColour;
            }
        }

        /// <summary>
        /// 图标：服务端只下发「图库编号 + 图库内索引」，图库必须已在客户端本地加载。
        /// 未配图标 / 图库缺失 / 索引越界时，直接不创建图标控件（不留空白占位）。
        /// </summary>
        private DXControl CreateItemIcon(DXControl parent, HuodonglanItem item)
        {
            if (item.Tuku == HuodongIcon.无 || item.TukuIndex < 0) return null;

            LibraryFile file;

            switch (item.Tuku)
            {
                case HuodongIcon.GameInter:
                    file = LibraryFile.GameInter;
                    break;

                case HuodongIcon.GameInter2:
                    file = LibraryFile.GameInter2;
                    break;

                default:
                    return null;
            }

            try
            {
                DXImageControl icon = new DXImageControl
                {
                    Parent = parent,
                    LibraryFile = file,
                    Index = item.TukuIndex,
                    Location = new Point(10, 10),
                };

                // 图库缺失或索引越界时 Size 为 0，直接销毁避免留白
                if (icon.Library == null || icon.Size.IsEmpty || icon.Size.Width <= 0 || icon.Size.Height <= 0)
                {
                    icon.Dispose();
                    return null;
                }

                return icon;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>把标签页内的图标与正文按当前窗口尺寸重新排版。</summary>
        private void LayoutItemTab(DXTab tab)
        {
            if (tab == null || tab.IsDisposed) return;
            if (TabControl == null || TabControl.IsDisposed) return;

            const int Padding = 10;
            const int IconGap = 8;

            int pageWidth = Math.Max(0, TabControl.Size.Width);
            int pageHeight = Math.Max(0, TabControl.Size.Height - tab.Location.Y);

            tab.Size = new Size(pageWidth, pageHeight);

            ItemTabParts parts = tab.Tag as ItemTabParts;
            if (parts == null) return;

            int left = Padding;
            int top = Padding;

            if (parts.Icon != null && !parts.Icon.IsDisposed)
            {
                parts.Icon.Location = new Point(left, top);
                left += parts.Icon.Size.Width + IconGap;
            }

            if (parts.Label == null || parts.Label.IsDisposed) return;

            parts.Label.Location = new Point(left, top);
            parts.Label.Size = new Size(Math.Max(0, pageWidth - left - Padding), Math.Max(0, pageHeight - Padding * 2));
        }

        /// <summary>统一换行为 \r\n，保证 TextRenderer 正确断行。</summary>
        private static string NormalizeNewlines(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        private sealed class ItemTabParts
        {
            public DXControl Icon;
            public DXLabel Label;
        }

        #endregion

        #region Methods

        public void SetContent(List<string> content)
        {
            ContentLabel.Text = content == null ? string.Empty : string.Join("\r\n", content);
        }

        /// <summary>
        /// 设置正文样式。字体名不存在时回落到原字体，避免登录时因服务端配置了一个本机没有的字体而异常。
        /// </summary>
        public void SetFont(string fontName, float fontSize, Color colour)
        {
            if (!string.IsNullOrEmpty(fontName) && ContentLabel != null)
                ContentLabel.Font = CreateFont(fontName, fontSize, ContentLabel.Font);

            if (!colour.IsEmpty)
                ContentLabel.ForeColour = colour;

            Relayout();
        }

        private static Font CreateFont(string fontName, float fontSize, Font fallback)
        {
            float size = CEnvir.FontSize(fontSize <= 0F ? 8F : fontSize);
            if (size < 6F) size = 6F;

            try
            {
                return new Font(fontName, size);
            }
            catch
            {
                if (fallback != null)
                    return new Font(fallback.FontFamily, size, fallback.Style);

                return new Font(Config.FontName, size);
            }
        }

        private static Font CreateFont(Font source)
        {
            if (source == null) return new Font(Config.FontName, CEnvir.FontSize(8F));

            try
            {
                return new Font(source.FontFamily, source.Size, source.Style);
            }
            catch
            {
                return new Font(Config.FontName, CEnvir.FontSize(8F));
            }
        }

        private void Relayout()
        {
            if (TabControl == null || TabControl.IsDisposed) return;

            TabControl.Location = ClientArea.Location;
            TabControl.Size = ClientArea.Size;

            if (ContentLabel != null && !ContentLabel.IsDisposed)
            {
                ContentLabel.Location = new Point(10, 10);
                ContentLabel.Size = new Size(Math.Max(0, ClientArea.Width - 20), Math.Max(0, ClientArea.Height - 20));
            }

            foreach (DXTab tab in ItemTabs)
                LayoutItemTab(tab);
        }

        public override void OnClientAreaChanged(Rectangle oValue, Rectangle nValue)
        {
            base.OnClientAreaChanged(oValue, nValue);

            if (ContentLabel != null)
                Relayout();
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                ItemTabs.Clear();

                ContentLabel = null;
                TabControl = null;
            }
        }

        #endregion
    }
}
