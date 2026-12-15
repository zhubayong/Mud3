using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Client.Scenes.Views
{
    public class MenuDialog : DXImageControl
    {
        public DXLabel TitleLabel;

        public DXButton CloseButton;
        public DXButton SettingsButton, HelpButton, GuildButton, StorageButton, RankingButton, CompanionButton, LeaveButton, HelperButton;

        public WindowSetting Settings;
        public WindowType Type => WindowType.MenuBox;

        public void LoadSettings()
        {
            if (Type == WindowType.None || !CEnvir.Loaded) return;

            Settings = CEnvir.WindowSettings.Binding.FirstOrDefault(x => x.Resolution == Config.GameSize && x.Window == Type);

            if (Settings != null)
            {
                ApplySettings();
                return;
            }

            Settings = CEnvir.WindowSettings.CreateNewObject();
            Settings.Resolution = Config.GameSize;
            Settings.Window = Type;
            Settings.Size = Size;
            Settings.Location = Location;
        }

        public void ApplySettings()
        {
            if (Settings == null) return;

            Location = Settings.Location;

            Visible = Settings.Visible;
        }

        public override void OnLocationChanged(Point oValue, Point nValue)
        {
            base.OnLocationChanged(oValue, nValue);

            if (Settings != null && IsMoving)
                Settings.Location = nValue;
        }

        public override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            switch (e.KeyCode)
            {
                case Keys.Escape:
                    if (CloseButton.Visible)
                    {
                        CloseButton.InvokeMouseClick();
                        if (!Config.EscapeCloseAll)
                            e.Handled = true;
                    }
                    break;
            }
        }

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            if (IsVisible)
                BringToFront();

            base.OnIsVisibleChanged(oValue, nValue);
        }

        public MenuDialog()
        {
            LibraryFile = LibraryFile.Interface;
            Index = 279;
            Sort = true;
            Movable = true;
            DropShadow = true;

            CloseButton = new DXButton
            {
                Parent = this,
                Index = 15,
                LibraryFile = LibraryFile.Interface,
                Hint = CEnvir.Language.CommonControlClose,
                HintPosition = HintPosition.TopLeft
            };
            CloseButton.Location = new Point(152 - CloseButton.Size.Width - 3, 3);
            CloseButton.MouseClick += (o, e) => Visible = false;

            TitleLabel = new DXWindowTitleLabel
            {
                Text = CEnvir.Language.MenuDialogTitle,
                Parent = this,
            };

            SettingsButton = new DXButton
            {
                Location = new Point(26, 36),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogSettingsButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogSettingsButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.ConfigWindow)),
            };
            SettingsButton.MouseClick += (o, e) =>
            {
                DXConfigWindow box = GameScene.Game?.ConfigBox;

                if (box == null) return;

                box.Visible = !box.Visible;

                if (box.Visible)
                    GameScene.Game.CenterWindow(box);

                try
                {
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "helper_open.log"),
                        System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " settings click -> Visible=" + box.Visible +
                        " size=" + box.Size.Width + "x" + box.Size.Height +
                        " loc=" + box.Location.X + "," + box.Location.Y +
                        " children=" + box.Controls.Count + System.Environment.NewLine);
                }
                catch { }
            };

            HelpButton = new DXButton
            {
                Location = new Point(26, 62),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogHelpButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogHelpButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.HelpWindow)),
            };
            HelpButton.MouseClick += (o, e) => GameScene.Game.HelpBox.Visible = !GameScene.Game.HelpBox.Visible;

            GuildButton = new DXButton
            {
                Location = new Point(26, 88),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogGuildButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogGuildButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.GuildWindow)),
            };
            GuildButton.MouseClick += (o, e) => GameScene.Game.GuildBox.Visible = !GameScene.Game.GuildBox.Visible;

            StorageButton = new DXButton
            {
                Location = new Point(26, 114),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogStorageButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogStorageButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.StorageWindow)),
            };
            StorageButton.MouseClick += (o, e) => GameScene.Game.StorageBox.Visible = !GameScene.Game.StorageBox.Visible;

            RankingButton = new DXButton
            {
                Location = new Point(26, 140),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogRankingButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogRankingButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.RankingWindow)),
            };
            RankingButton.MouseClick += (o, e) => GameScene.Game.RankingBox.Visible = !GameScene.Game.RankingBox.Visible;

            CompanionButton = new DXButton
            {
                Location = new Point(26, 166),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogCompanionButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogCompanionButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.CompanionWindow)),
            };
            CompanionButton.MouseClick += (o, e) => GameScene.Game.CompanionBox.Visible = !GameScene.Game.CompanionBox.Visible;

            LeaveButton = new DXButton
            {
                Location = new Point(26, 218),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = CEnvir.Language.MenuDialogLeaveButtonLabel },
                Hint = string.Format(CEnvir.Language.MenuDialogLeaveButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.ExitGameWindow)),
            };
            LeaveButton.MouseClick += (o, e) => GameScene.Game.ExitBox.Visible = true;

            // 辅助挂机（自动挂机打怪 / 自动拾取 / 自动吃药）
            HelperButton = new DXButton
            {
                Location = new Point(26, 192),
                Size = new Size(100, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
                Parent = this,
                Label = { Text = "辅助挂机" },
                Hint = string.Format("自动挂机 / 自动拾取 / 自动吃药（快捷键 {0}）", CEnvir.GetKeyBindLabel(KeyBindAction.HelperWindow)),
            };
            HelperButton.MouseClick += (o, e) =>
            {
                BigPatchDialog box = GameScene.Game?.BigPatchBox;

                if (box == null) return;

                box.Visible = !box.Visible;
            };
        }

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (TitleLabel != null)
                {
                    if (!TitleLabel.IsDisposed)
                        TitleLabel.Dispose();

                    TitleLabel = null;
                }

                if (CloseButton != null)
                {
                    if (!CloseButton.IsDisposed)
                        CloseButton.Dispose();

                    CloseButton = null;
                }

                if (SettingsButton != null)
                {
                    if (!SettingsButton.IsDisposed)
                        SettingsButton.Dispose();

                    SettingsButton = null;
                }

                if (HelpButton != null)
                {
                    if (!HelpButton.IsDisposed)
                        HelpButton.Dispose();

                    HelpButton = null;
                }

                if (GuildButton != null)
                {
                    if (!GuildButton.IsDisposed)
                        GuildButton.Dispose();

                    GuildButton = null;
                }

                if (StorageButton != null)
                {
                    if (!StorageButton.IsDisposed)
                        StorageButton.Dispose();

                    StorageButton = null;
                }

                if (RankingButton != null)
                {
                    if (!RankingButton.IsDisposed)
                        RankingButton.Dispose();

                    RankingButton = null;
                }

                if (CompanionButton != null)
                {
                    if (!CompanionButton.IsDisposed)
                        CompanionButton.Dispose();

                    CompanionButton = null;
                }

                if (LeaveButton != null)
                {
                    if (!LeaveButton.IsDisposed)
                        LeaveButton.Dispose();

                    LeaveButton = null;
                }
            }
        }

        #endregion
    }
}
