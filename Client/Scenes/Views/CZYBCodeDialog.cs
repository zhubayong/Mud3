using System.Drawing;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 元宝充值（微信 / 支付宝扫码）。
    /// 移植自老版本 CZYBCodeDialog：两个页签各显示一张收款码图片。
    ///
    /// 图片来源优先级：
    ///   1) GameInter.Zl 的 index 200（微信）/ 201（支付宝）—— 与老版本一致，运营方自行导入；
    ///   2) 兜底用 Data\PayCode.Zl 的 index 0 / 1 —— 由 ZDApp/make_paycode_lib.py 生成；
    ///   3) 两者都缺时，页签内显示导入指引文字，不留空白。
    ///
    /// 到账方式：扫码付款 -> 备注角色名并联系客服领取卡密 -> 游戏内 @REDEEM 卡密 自助兑换。
    ///
    /// 尺寸：窗口宽度按"说明文字实际像素宽度"与"收款码宽度"取大者，
    /// 避免不同字体 / UI 缩放下文字被裁掉（老版本固定 220 宽，中文一律溢出）。
    /// </summary>
    public sealed class CZYBCodeDialog : DXWindow
    {
        /// <summary>GameInter.Zl 中的收款码索引（与老版本保持一致）。</summary>
        public const int WechatGameInterIndex = 200;
        public const int AlipayGameInterIndex = 201;

        /// <summary>PayCode.Zl 中的兜底索引。</summary>
        public const int WechatPayCodeIndex = 0;
        public const int AlipayPayCodeIndex = 1;

        private static readonly Size DefaultCodeSize = new Size(216, 284);

        private const int TabPaddingHeight = 12;
        private const int TabButtonHeight = 32;
        private const int SideMargin = 14;
        private const int LineHeight = 18;
        private const int MinContentWidth = 260;

        /// <summary>底部说明，三行。顺序即显示顺序。</summary>
        private static readonly string[] FooterLines =
        {
            "充值比例 1 : 100（1 元 = 100 元宝）",
            "付款时备注角色名，凭截图联系客服领取卡密",
            "游戏内输入 @REDEEM M3-XXXX-XXXX-XXXX 立即到账",
        };

        private static readonly Color[] FooterColours =
        {
            Color.FromArgb(198, 166, 99),
            Color.White,
            Color.FromArgb(120, 220, 120),
        };

        public DXTab WechatTab { get; private set; }
        public DXTab AlipayTab { get; private set; }

        public DXImageControl WechatImage { get; private set; }
        public DXImageControl AlipayImage { get; private set; }

        public DXLabel WechatFallback { get; private set; }
        public DXLabel AlipayFallback { get; private set; }

        public override WindowType Type => WindowType.CZYBCodeBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        public CZYBCodeDialog()
        {
            Size wechatSize = ResolveCodeSize(WechatGameInterIndex, WechatPayCodeIndex);
            Size alipaySize = ResolveCodeSize(AlipayGameInterIndex, AlipayPayCodeIndex);

            int codeWidth = System.Math.Max(wechatSize.Width, alipaySize.Width);
            int codeHeight = System.Math.Max(wechatSize.Height, alipaySize.Height);

            // 文字宽度实测，窗口取"图 + 文字"两者的大者，保证不裁字
            int textWidth = 0;
            foreach (string line in FooterLines)
                textWidth = System.Math.Max(textWidth, MeasureWidth(line));

            int contentWidth = System.Math.Max(MinContentWidth,
                System.Math.Max(codeWidth, textWidth) + SideMargin * 2);
            int textAreaHeight = FooterLines.Length * LineHeight + 6;
            int tabAreaHeight = codeHeight + TabPaddingHeight + TabButtonHeight;

            HasTitle = true;
            HasFooter = true;
            SetClientSize(new Size(contentWidth, tabAreaHeight + textAreaHeight));
            TitleLabel.Text = "元宝充值";

            DXTabControl tabControl = new DXTabControl
            {
                Parent = this,
                Location = ClientArea.Location,
                Size = new Size(ClientArea.Width, tabAreaHeight),
            };

            WechatTab = BuildTab(tabControl, "微信", contentWidth, codeHeight, wechatSize,
                out DXImageControl wechatImage, out DXLabel wechatFallback);
            WechatImage = wechatImage;
            WechatFallback = wechatFallback;

            AlipayTab = BuildTab(tabControl, "支付宝", contentWidth, codeHeight, alipaySize,
                out DXImageControl alipayImage, out DXLabel alipayFallback);
            AlipayImage = alipayImage;
            AlipayFallback = alipayFallback;

            BuildFooterText(tabAreaHeight, contentWidth);

            RefreshCodeImages();
        }

        private DXTab BuildTab(DXTabControl parent, string title, int contentWidth, int codeHeight, Size imageSize,
            out DXImageControl image, out DXLabel fallback)
        {
            DXTab tab = new DXTab
            {
                Parent = parent,
                Border = true,
            };
            tab.TabButton.Label.Text = title;

            int imageWidth = imageSize.Width > 0 ? imageSize.Width : DefaultCodeSize.Width;
            int imageHeight = imageSize.Height > 0 ? imageSize.Height : DefaultCodeSize.Height;

            // 水平居中：窗口可能因文字更宽而比图宽
            int x = System.Math.Max(0, (contentWidth - imageWidth) / 2);
            int y = TabPaddingHeight + System.Math.Max(0, (codeHeight - imageHeight) / 2);

            image = new DXImageControl
            {
                Parent = tab,
                LibraryFile = LibraryFile.GameInter,
                Index = title == "微信" ? WechatGameInterIndex : AlipayGameInterIndex,
                Location = new Point(x, y),
                IsControl = false,
            };

            fallback = new DXLabel
            {
                Parent = tab,
                Location = new Point(SideMargin, TabPaddingHeight),
                Size = new Size(contentWidth - SideMargin * 2, codeHeight),
                AutoSize = false,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                           | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix,
                Text = "收款码图片尚未导入\r\n\r\n用 LibraryEditor 打开 Data\\GameInter.Zl\r\n导入到 index "
                       + (title == "微信" ? WechatGameInterIndex : AlipayGameInterIndex),
                ForeColour = Color.FromArgb(255, 130, 130),
                Visible = false,
                IsControl = false,
            };

            return tab;
        }

        private void BuildFooterText(int tabAreaHeight, int contentWidth)
        {
            int top = ClientArea.Y + tabAreaHeight + 4;
            int width = ClientArea.Width - SideMargin * 2;

            for (int i = 0; i < FooterLines.Length; i++)
            {
                new DXLabel
                {
                    Parent = this,
                    Location = new Point(ClientArea.X + SideMargin, top + i * LineHeight),
                    Size = new Size(width, LineHeight - 2),
                    AutoSize = false,
                    DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix,
                    Text = FooterLines[i],
                    ForeColour = FooterColours[i],
                    IsControl = false,
                };
            }
        }

        /// <summary>按标签实际字体量出文字像素宽度；量不出时用字数估算兜底。</summary>
        private static int MeasureWidth(string text)
        {
            try
            {
                using (Font font = new Font(Config.FontName, CEnvir.FontSize(8F)))
                {
                    Size size = DXLabel.GetSize(text, font, false);
                    if (size.Width > 0) return size.Width;
                }
            }
            catch
            {
                // 忽略：退回估算值
            }

            return text.Length * 14;
        }

        /// <summary>
        /// 刷新两张收款码的显示状态：优先进 GameInter，再退 PayCode，最后退文字指引。
        /// 库是按需加载的，所以窗口每次显示时都重新判断一次。
        /// </summary>
        public void RefreshCodeImages()
        {
            ApplyAvailability(WechatImage, WechatFallback, WechatGameInterIndex, WechatPayCodeIndex);
            ApplyAvailability(AlipayImage, AlipayFallback, AlipayGameInterIndex, AlipayPayCodeIndex);
        }

        private static void ApplyAvailability(DXImageControl image, DXLabel fallback, int gameInterIndex, int payCodeIndex)
        {
            if (image == null) return;

            if (HasImage(LibraryFile.GameInter, gameInterIndex))
            {
                image.LibraryFile = LibraryFile.GameInter;
                image.Index = gameInterIndex;
                image.Visible = true;
                if (fallback != null) fallback.Visible = false;
                return;
            }

            if (HasImage(LibraryFile.PayCode, payCodeIndex))
            {
                image.LibraryFile = LibraryFile.PayCode;
                image.Index = payCodeIndex;
                image.Visible = true;
                if (fallback != null) fallback.Visible = false;
                return;
            }

            image.Visible = false;
            if (fallback != null) fallback.Visible = true;
        }

        private static bool HasImage(LibraryFile file, int index)
        {
            if (!CEnvir.LibraryList.TryGetValue(file, out MirLibrary library) || library == null)
                return false;

            Size size = library.GetSize(index);
            return size.Width > 0 && size.Height > 0;
        }

        /// <summary>取图片尺寸；GameInter 没有就试 PayCode，都没有则用默认值。</summary>
        private static Size ResolveCodeSize(int gameInterIndex, int payCodeIndex)
        {
            if (CEnvir.LibraryList.TryGetValue(LibraryFile.GameInter, out MirLibrary gameInter) && gameInter != null)
            {
                Size size = gameInter.GetSize(gameInterIndex);
                if (size.Width > 0 && size.Height > 0) return size;
            }

            if (CEnvir.LibraryList.TryGetValue(LibraryFile.PayCode, out MirLibrary payCode) && payCode != null)
            {
                Size size = payCode.GetSize(payCodeIndex);
                if (size.Width > 0 && size.Height > 0) return size;
            }

            return DefaultCodeSize;
        }

        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);

            if (nValue)
            {
                RefreshCodeImages();
                BringToFront();
            }
        }
    }
}
