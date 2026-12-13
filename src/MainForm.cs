using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace GravSwitch
{
    internal sealed class MainForm : Form
    {
        public const string WindowTitle = "GravSwitch — Antigravity Hesap Değiştirici";
        private const string DefaultStatusText = "Antigravity hesap değiştirici";

        private readonly ListView profileList;
        private readonly Label activeLabel;
        private readonly Label statusLabel;
        private readonly Button switchButton;
        private readonly Button saveButton;
        private readonly Button refreshButton;
        private bool busy;

        public MainForm()
        {
            Text = WindowTitle;
            ClientSize = new Size(640, 340);
            MinimumSize = new Size(560, 280);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14);
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            // ── Başlık ──────────────────────────────────────────────────────
            TableLayoutPanel header = new TableLayoutPanel();
            header.Dock = DockStyle.Fill;
            header.AutoSize = true;
            header.ColumnCount = 2;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Margin = new Padding(0, 0, 0, 10);

            FlowLayoutPanel titles = new FlowLayoutPanel();
            titles.AutoSize = true;
            titles.FlowDirection = FlowDirection.TopDown;
            titles.WrapContents = false;
            titles.Margin = new Padding(0);

            Label title = new Label();
            title.Text = "GravSwitch";
            title.Font = new Font("Segoe UI", 17F, FontStyle.Bold);
            title.AutoSize = true;
            title.Margin = new Padding(0);
            titles.Controls.Add(title);

            statusLabel = new Label();
            statusLabel.Text = DefaultStatusText;
            statusLabel.ForeColor = Color.FromArgb(85, 85, 85);
            statusLabel.AutoSize = true;
            statusLabel.Margin = new Padding(0, 2, 0, 0);
            titles.Controls.Add(statusLabel);
            header.Controls.Add(titles, 0, 0);

            activeLabel = new Label();
            activeLabel.AutoSize = true;
            activeLabel.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            activeLabel.TextAlign = ContentAlignment.MiddleRight;
            activeLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            activeLabel.Margin = new Padding(8, 6, 0, 0);
            header.Controls.Add(activeLabel, 1, 0);
            root.Controls.Add(header, 0, 0);

            // ── Profil listesi ──────────────────────────────────────────────
            TableLayoutPanel listSection = new TableLayoutPanel();
            listSection.Dock = DockStyle.Fill;
            listSection.ColumnCount = 1;
            listSection.RowCount = 2;
            listSection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            listSection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            listSection.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            listSection.Margin = new Padding(0);

            Label listTitle = new Label();
            listTitle.Text = "Kayıtlı hesaplar";
            listTitle.ForeColor = Color.FromArgb(85, 85, 85);
            listTitle.AutoSize = true;
            listTitle.Margin = new Padding(0, 0, 0, 4);
            listSection.Controls.Add(listTitle, 0, 0);

            profileList = new ListView();
            profileList.Dock = DockStyle.Fill;
            profileList.View = View.Details;
            profileList.FullRowSelect = true;
            profileList.MultiSelect = false;
            profileList.HideSelection = false;
            profileList.BorderStyle = BorderStyle.FixedSingle;
            profileList.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            profileList.Font = new Font("Segoe UI", 10F);
            profileList.Columns.Add("Hesap", 340, HorizontalAlignment.Left);
            profileList.Columns.Add("Durum", 120, HorizontalAlignment.Center);
            profileList.Columns.Add("Son kayıt", 135, HorizontalAlignment.Center);
            profileList.DoubleClick += delegate { SwitchSelected(); };
            profileList.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    SwitchSelected();
                    e.Handled = true;
                }
            };
            profileList.SelectedIndexChanged += delegate { UpdateButtons(); };
            profileList.Resize += delegate { ResizeColumns(); };
            listSection.Controls.Add(profileList, 0, 1);
            root.Controls.Add(listSection, 0, 1);

            // ── Butonlar ────────────────────────────────────────────────────
            TableLayoutPanel buttons = new TableLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.AutoSize = true;
            buttons.ColumnCount = 4;
            buttons.Margin = new Padding(0, 10, 0, 0);
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            saveButton = MakeButton("Mevcut hesabı kaydet", false);
            saveButton.Click += delegate { SaveCurrent(); };
            buttons.Controls.Add(saveButton, 0, 0);

            refreshButton = MakeButton("Yenile", false);
            refreshButton.Margin = new Padding(8, 0, 0, 0);
            refreshButton.Click += delegate { RefreshProfiles(false); };
            buttons.Controls.Add(refreshButton, 2, 0);

            switchButton = MakeButton("Seçili hesaba geç", true);
            switchButton.Margin = new Padding(8, 0, 0, 0);
            switchButton.Click += delegate { SwitchSelected(); };
            buttons.Controls.Add(switchButton, 3, 0);
            root.Controls.Add(buttons, 0, 2);

            RefreshProfiles(false);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ResizeColumns();
        }

        private void ResizeColumns()
        {
            if (profileList.Columns.Count >= 3)
            {
                int fixedWidth = profileList.Columns[1].Width + profileList.Columns[2].Width + 8;
                profileList.Columns[0].Width = Math.Max(200, profileList.ClientSize.Width - fixedWidth);
            }
        }

        private static Button MakeButton(string text, bool bold)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.Padding = new Padding(10, 3, 10, 3);
            button.UseVisualStyleBackColor = true;
            if (bold)
                button.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            return button;
        }

        // ── Veri ────────────────────────────────────────────────────────────
        private static string FormatHealthText(ProfileHealth health, bool isActive)
        {
            string prefix = isActive ? "aktif · " : string.Empty;
            switch (health)
            {
                case ProfileHealth.Ready:
                    return isActive ? "aktif" : "hazır";
                case ProfileHealth.MissingRefreshToken:
                    return prefix + "refresh eksik";
                case ProfileHealth.MissingCredential:
                    return prefix + "wincred eksik";
                case ProfileHealth.Corrupted:
                default:
                    return prefix + "bozuk";
            }
        }

        private void RefreshProfiles(bool resetSelection)
        {
            if (busy)
                return;

            string previousSelection = (!resetSelection && profileList.SelectedItems.Count > 0)
                ? (string)profileList.SelectedItems[0].Tag
                : null;

            profileList.BeginUpdate();
            try
            {
                profileList.Items.Clear();

                string active = AccountSwitcher.GetActiveEmail();
                activeLabel.Text = string.IsNullOrEmpty(active)
                    ? "Aktif: algılanamadı"
                    : "Aktif: " + active;

                AccountSwitcher.RepairProfileMetadata(active);
                string[] profiles = AccountSwitcher.ListProfiles();

                ListViewItem preservedItem = null;
                ListViewItem firstOtherReady = null;
                ListViewItem activeItem = null;

                foreach (string name in profiles)
                {
                    ProfileInfo info = AccountSwitcher.InspectProfile(name);
                    bool isActive = !string.IsNullOrEmpty(active) &&
                                    string.Equals(info.Email, active, StringComparison.OrdinalIgnoreCase);

                    string statusText = FormatHealthText(info.Health, isActive);
                    string savedText = info.SavedAtUtc.HasValue
                        ? info.SavedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                        : "-";

                    ListViewItem item = new ListViewItem(info.Email);
                    item.Tag = name;
                    item.SubItems.Add(statusText);
                    item.SubItems.Add(savedText);

                    if (isActive)
                    {
                        item.BackColor = Color.FromArgb(227, 244, 229);
                        activeItem = item;
                    }

                    if (info.Health == ProfileHealth.MissingRefreshToken ||
                        info.Health == ProfileHealth.MissingCredential)
                    {
                        item.ForeColor = Color.FromArgb(161, 92, 0);
                    }
                    else if (info.Health == ProfileHealth.Corrupted)
                    {
                        item.ForeColor = Color.FromArgb(180, 35, 24);
                    }

                    if (!isActive && info.Health == ProfileHealth.Ready && firstOtherReady == null)
                        firstOtherReady = item;

                    if (!string.IsNullOrEmpty(previousSelection) &&
                        string.Equals(name, previousSelection, StringComparison.OrdinalIgnoreCase))
                    {
                        preservedItem = item;
                    }

                    profileList.Items.Add(item);
                }

                ListViewItem toSelect = preservedItem ?? firstOtherReady ?? activeItem;
                if (toSelect != null)
                {
                    toSelect.Selected = true;
                    toSelect.Focused = true;
                }

                statusLabel.Text = profiles.Length == 0
                    ? "Kayıtlı hesap yok. Giriş yapıp \"Mevcut hesabı kaydet\" butonunu kullan."
                    : DefaultStatusText;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Profil listesi yenilenemedi: " + ex.Message,
                                "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                profileList.EndUpdate();
                UpdateButtons();
            }
        }

        private void UpdateButtons()
        {
            switchButton.Enabled = !busy && profileList.SelectedItems.Count > 0;
            saveButton.Enabled = !busy;
            refreshButton.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void SetBusy(bool value)
        {
            busy = value;
            profileList.Enabled = !value;
            UpdateButtons();
            UseWaitCursor = value;
        }

        private void InvokeUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(action);
            }
            catch (InvalidOperationException) { }
        }

        // ── Eylemler ────────────────────────────────────────────────────────
        private void SaveCurrent()
        {
            if (busy)
                return;

            string email = AccountSwitcher.GetActiveEmail();
            if (string.IsNullOrEmpty(email))
            {
                email = EmailPrompt.Ask(this, "");
                if (email == null)
                    return;
            }

            DialogResult answer = MessageBox.Show(
                this,
                "\"" + email + "\" hesabının oturumu profil olarak kaydedilsin mi?",
                "Hesabı kaydet",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
                return;

            try
            {
                OpResult result = AccountSwitcher.SaveProfile(email);
                string detail = result.Log.ToString().Trim();
                if (result.Ok)
                {
                    RefreshProfiles(false);
                    if (result.Warning)
                    {
                        MessageBox.Show(
                            this,
                            "\"" + email + "\" hesabı uyarıyla kaydedildi:\n\n" + detail,
                            "Uyarıyla kaydedildi",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                    else
                    {
                        MessageBox.Show(this, "\"" + email + "\" hesabı kaydedildi.",
                                        "Kaydedildi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else
                {
                    MessageBox.Show(this, string.IsNullOrEmpty(detail) ? "Profil kaydedilemedi." : detail,
                                    "Kaydedilemedi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Kaydetme hatası",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SwitchSelected()
        {
            if (busy || profileList.SelectedItems.Count == 0)
                return;

            string profileName = (string)profileList.SelectedItems[0].Tag;
            ProfileInfo info = AccountSwitcher.InspectProfile(profileName);
            string email = info.Email;

            if (info.Health == ProfileHealth.MissingCredential ||
                info.Health == ProfileHealth.Corrupted)
            {
                MessageBox.Show(
                    this,
                    "\"" + email + "\" profiline geçilemiyor: " + info.Detail
                    + "\n\nBu hesaba Antigravity'de giriş yapıp yeniden kaydet.",
                    "Profil kullanılamıyor",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            string active = AccountSwitcher.GetActiveEmail();
            bool isSameActive = !string.IsNullOrEmpty(active) &&
                                string.Equals(email, active, StringComparison.OrdinalIgnoreCase);

            string prompt = isSameActive
                ? "\"" + email + "\" zaten aktif hesap.\n\n"
                  + "Yine de kayıtlı oturumu yeniden yükleyip Antigravity'yi yeniden başlatmak istiyor musun?"
                : "\"" + email + "\" hesabına geçilecek.\n\n"
                  + "Antigravity nazikçe kapatılacak, mevcut hesabın oturumu kaydedilecek "
                  + "ve IDE hemen yeni hesapla yeniden başlatılacak. Devam edilsin mi?";

            DialogResult answer = MessageBox.Show(
                this, prompt, "Hesap değiştir",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
                return;

            SetBusy(true);
            statusLabel.Text = "Geçiş başladı: " + email;

            Action<string> onProgress = delegate(string line)
            {
                InvokeUi(delegate() { statusLabel.Text = line; });
            };

            Thread thread = new Thread(delegate()
            {
                OpResult result;
                try
                {
                    result = AccountSwitcher.SwitchProfile(profileName, onProgress);
                }
                catch (Exception ex)
                {
                    result = OpResult.Fail("HATA: " + ex.Message);
                }
                InvokeUi(delegate() { OnSwitchDone(result); });
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void OnSwitchDone(OpResult result)
        {
            SetBusy(false);
            RefreshProfiles(result.Ok);

            string detail = result.Log.ToString().Trim();
            if (!result.Ok)
            {
                MessageBox.Show(this, string.IsNullOrEmpty(detail) ? "Hesap değiştirilemedi." : detail,
                                "Geçiş başarısız", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (result.Warning)
            {
                MessageBox.Show(this,
                                "Kimlik bilgileri değiştirildi ancak bazı adımlar uyarı verdi:\n\n" + detail,
                                "Uyarı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this,
                            "Hesap değiştirildi ve Antigravity yeniden başlatıldı.",
                            "Geçiş tamamlandı", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy)
            {
                DialogResult answer = MessageBox.Show(
                    this, "Bir işlem sürüyor. Yine de kapatılsın mı?", "Çık",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            base.OnFormClosing(e);
        }
    }

    internal sealed class EmailPrompt : Form
    {
        private readonly TextBox input;

        private EmailPrompt(Form owner, string initial)
        {
            Text = "E-posta gerekli";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(400, 145);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            if (owner != null)
                Font = owner.Font;

            Label label = new Label();
            label.Text = "Aktif hesabın e-postası okunamadı.\nKaydetmek istediğin adresi yaz:";
            label.AutoSize = true;
            label.Location = new Point(14, 12);
            Controls.Add(label);

            input = new TextBox();
            input.Location = new Point(17, 58);
            input.Width = 366;
            input.Text = initial;
            Controls.Add(input);

            Button ok = new Button();
            ok.Text = "Kaydet";
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(222, 98);
            ok.Width = 78;
            ok.Click += delegate
            {
                if (!AccountSwitcher.IsValidEmail(input.Text))
                {
                    MessageBox.Show(this, "Geçerli bir e-posta adresi gir.", "E-posta",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                }
            };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "İptal";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(306, 98);
            cancel.Width = 78;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public static string Ask(Form owner, string initial)
        {
            using (EmailPrompt dialog = new EmailPrompt(owner, initial))
            {
                return dialog.ShowDialog(owner) == DialogResult.OK
                    ? dialog.input.Text.Trim()
                    : null;
            }
        }
    }
}
