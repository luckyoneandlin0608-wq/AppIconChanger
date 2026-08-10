using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

internal delegate string NativeManagedAppReapplyHandler(NativeManagedAppProfile profile);

internal sealed class NativeManagedAppsDialog : DpiAwareDialogForm
{
    private readonly NativeManagedAppReapplyHandler reapplyHandler;
    private readonly ListView list;
    private readonly TextBox details;
    private readonly Label summary;
    private readonly Button reapplyButton;
    private readonly Button stopManagingButton;

    public NativeManagedAppsDialog(NativeManagedAppReapplyHandler handler, Icon productIcon, Font bodyFont)
    {
        reapplyHandler = handler;
        Text = L("已管理应用", "Managed apps");
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(980, 640);
        MinimumSize = new Size(760, 500);
        BackColor = Color.FromArgb(255, 247, 251);
        ForeColor = Color.FromArgb(62, 44, 70);
        Font = bodyFont ?? SystemFonts.MessageBoxFont;
        if (productIcon != null)
        {
            Icon = productIcon;
        }

        TableLayoutPanel root = new TableLayoutPanel();
        root.Dock = DockStyle.Fill;
        root.Padding = new Padding(18);
        root.ColumnCount = 1;
        root.RowCount = 5;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 38F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        Label title = new Label();
        title.AutoSize = true;
        title.Text = L("应用更新检测与重应用", "Update detection and reapply");
        title.Font = new Font(Font.FontFamily, 15F, FontStyle.Bold);
        title.ForeColor = Color.FromArgb(74, 45, 88);
        title.Margin = new Padding(0, 0, 0, 4);
        root.Controls.Add(title, 0, 0);

        summary = new Label();
        summary.AutoSize = true;
        summary.MaximumSize = new Size(900, 0);
        summary.Text = L("扫描只在打开工具或点击刷新时执行；不会常驻后台，也不会静默修改文件。", "Scans run only on app startup or refresh; there is no background watcher and no silent file modification.");
        summary.ForeColor = Color.FromArgb(126, 78, 112);
        summary.Margin = new Padding(0, 0, 0, 12);
        root.Controls.Add(summary, 0, 1);

        list = new ListView();
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.HideSelection = false;
        list.MultiSelect = false;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.BackColor = Color.White;
        list.Columns.Add(L("应用", "App"), 230);
        list.Columns.Add(L("类型", "Type"), 150);
        list.Columns.Add(L("状态", "Status"), 230);
        list.Columns.Add(L("上次应用", "Last applied"), 220);
        list.SelectedIndexChanged += delegate { UpdateSelection(); };
        list.DoubleClick += delegate { InvokeReapply(); };
        list.Resize += delegate { AdjustColumnWidths(); };
        root.Controls.Add(list, 0, 2);

        details = new TextBox();
        details.Dock = DockStyle.Fill;
        details.Multiline = true;
        details.ReadOnly = true;
        details.ScrollBars = ScrollBars.Vertical;
        details.BackColor = Color.FromArgb(255, 252, 254);
        details.BorderStyle = BorderStyle.FixedSingle;
        details.Margin = new Padding(0, 10, 0, 10);
        root.Controls.Add(details, 0, 3);

        TableLayoutPanel actions = new TableLayoutPanel();
        actions.Dock = DockStyle.Fill;
        actions.AutoSize = true;
        actions.ColumnCount = 5;
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        Button refresh = NewButton(L("扫描更新", "Scan"), 138);
        refresh.Click += delegate { RefreshProfiles(null); };
        actions.Controls.Add(refresh, 0, 0);

        reapplyButton = NewButton(L("重应用选中", "Reapply selected"), 168);
        reapplyButton.Click += delegate { InvokeReapply(); };
        actions.Controls.Add(reapplyButton, 1, 0);

        stopManagingButton = NewButton(L("停止管理", "Stop managing"), 150);
        stopManagingButton.Click += delegate { StopManagingSelected(); };
        actions.Controls.Add(stopManagingButton, 2, 0);

        Button close = NewButton(L("关闭", "Close"), 116);
        close.DialogResult = DialogResult.OK;
        actions.Controls.Add(close, 4, 0);
        AcceptButton = reapplyButton;
        CancelButton = close;
        root.Controls.Add(actions, 0, 4);

        Shown += delegate { RefreshProfiles(null); };
        UpdateSelection();
    }

    private static Button NewButton(string text, int width)
    {
        Button button = new Button();
        button.Text = text;
        button.AutoSize = false;
        button.Width = width;
        button.Height = 36;
        button.Margin = new Padding(0, 0, 10, 0);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Color.FromArgb(225, 196, 232);
        button.BackColor = Color.White;
        button.ForeColor = Color.FromArgb(73, 48, 84);
        button.UseVisualStyleBackColor = false;
        return button;
    }

    private void RefreshProfiles(string selectedId)
    {
        Cursor previous = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            if (string.IsNullOrWhiteSpace(selectedId))
            {
                NativeManagedAppStatus selected = SelectedStatus;
                selectedId = selected == null ? string.Empty : selected.Profile.Id;
            }
            NativeManagedAppStatus[] statuses = NativeManagedAppDriftService.ScanAll();
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                int attention = 0;
                for (int i = 0; i < statuses.Length; i++)
                {
                    NativeManagedAppStatus status = statuses[i];
                    if (status == null || status.Profile == null) continue;
                    if (!string.Equals(status.Code, NativeManagedAppDriftService.Current, StringComparison.OrdinalIgnoreCase)) attention++;
                    ListViewItem item = new ListViewItem(status.Profile.DisplayName);
                    item.SubItems.Add(status.Profile.AppKind);
                    item.SubItems.Add(status.DisplayStatus);
                    item.SubItems.Add(FormatDate(status.Profile.LastAppliedUtc));
                    item.Tag = status;
                    if (status.NeedsReapply)
                    {
                        item.ForeColor = Color.FromArgb(184, 39, 112);
                    }
                    else if (!status.CanReapply)
                    {
                        item.ForeColor = Color.FromArgb(125, 95, 117);
                    }
                    list.Items.Add(item);
                    if (!string.IsNullOrWhiteSpace(selectedId) && string.Equals(status.Profile.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Selected = true;
                    }
                }
                summary.Text = statuses.Length == 0
                    ? L("尚无已管理应用。成功应用一次图标方案后会自动登记。", "No managed apps yet. A successful icon apply creates a profile automatically.")
                    : L("已管理：", "Managed: ") + statuses.Length + "    " + L("需关注：", "Attention: ") + attention + "    " + L("扫描仅由用户启动，不会静默修改。", "Scanning never changes files silently.");
            }
            finally
            {
                list.EndUpdate();
            }
            if (list.SelectedItems.Count == 0 && list.Items.Count > 0)
            {
                list.Items[0].Selected = true;
            }
            UpdateSelection();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L("扫描已管理应用失败。", "Managed-app scan failed.") + "\r\n\r\n" + NativeLocalizationService.LocalizeDisplayText(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = previous;
        }
    }

    private void UpdateSelection()
    {
        NativeManagedAppStatus status = SelectedStatus;
        reapplyButton.Enabled = status != null && status.CanReapply;
        stopManagingButton.Enabled = status != null;
        details.Text = status == null ? L("选择一个管理记录查看详情。", "Select a managed profile to view details.") : BuildDetails(status);
    }

    private NativeManagedAppStatus SelectedStatus
    {
        get
        {
            return list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as NativeManagedAppStatus : null;
        }
    }

    private void InvokeReapply()
    {
        NativeManagedAppStatus status = SelectedStatus;
        if (status == null || !status.CanReapply || reapplyHandler == null) return;
        try
        {
            string output = reapplyHandler(status.Profile);
            if (string.IsNullOrWhiteSpace(output)) return;
            MessageBox.Show(this, L("已完成重应用并建立新备份。", "Reapply completed with a new backup."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshProfiles(status.Profile.Id);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L("重应用失败，未更新管理基线。", "Reapply failed; the managed baseline was not updated.") + "\r\n\r\n" + NativeLocalizationService.LocalizeDisplayText(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void StopManagingSelected()
    {
        NativeManagedAppStatus status = SelectedStatus;
        if (status == null) return;
        DialogResult answer = MessageBox.Show(
            this,
            L("只删除这个管理记录和它私有保存的图标源，不删除 Icons、备份或目标应用文件。继续？", "Only this profile and its private source copy are removed. Icons, backups, and app files remain untouched. Continue?"),
            L("停止管理", "Stop managing"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        try
        {
            NativeManagedAppProfileService.StopManaging(status.Profile.Id);
            RefreshProfiles(null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L("停止管理失败，Icons、备份和目标应用未被删除。", "Stop managing failed; Icons, backups, and app files were not deleted.") + "\r\n\r\n" + NativeLocalizationService.LocalizeDisplayText(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string BuildDetails(NativeManagedAppStatus status)
    {
        NativeManagedAppProfile profile = status.Profile;
        NativeCompatibilityRule rule = NativeCompatibilityCatalog.GetRule(profile.AppKind);
        StringBuilder text = new StringBuilder();
        text.AppendLine(L("状态：", "Status: ") + NativeLocalizationService.LocalizeDisplayText(status.DisplayStatus) + " (" + status.Code + ")");
        text.AppendLine(L("说明：", "Detail: ") + NativeLocalizationService.LocalizeDisplayText(status.Detail));
        text.AppendLine(L("应用类型：", "App kind: ") + profile.AppKind + " [" + rule.SupportLevel + "]");
        text.AppendLine(L("目标：", "Target: ") + profile.InputPath);
        text.AppendLine(L("真实 EXE：", "Resolved EXE: ") + EmptyToNone(profile.ResolvedExe));
        text.AppendLine(L("重应用范围：", "Reapply scope: ") + profile.ReapplyScope);
        text.AppendLine(L("EXE 资源：", "EXE resource: ") + YesNo(profile.PatchExe));
        text.AppendLine(L("运行时资产：", "Runtime assets: ") + YesNo(profile.PatchRuntimeAssets));
        text.AppendLine(L("扫描深度：", "Scan depth: ") + profile.ScanDepth);
        text.AppendLine(L("图标源副本：", "Managed source: ") + profile.ManagedImagePath);
        text.AppendLine(L("最近备份：", "Latest backup: ") + EmptyToNone(profile.LastBackupFolder));
        text.AppendLine(L("最近应用：", "Last applied: ") + FormatDate(profile.LastAppliedUtc));
        return text.ToString().TrimEnd();
    }

    private static string FormatDate(string value)
    {
        DateTime date;
        if (DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out date))
        {
            return date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        return EmptyToNone(value);
    }

    private void AdjustColumnWidths()
    {
        if (list.ClientSize.Width <= 100 || list.Columns.Count != 4) return;
        int width = Math.Max(400, list.ClientSize.Width - 4);
        list.Columns[0].Width = (int)(width * 0.27F);
        list.Columns[1].Width = (int)(width * 0.17F);
        list.Columns[2].Width = (int)(width * 0.28F);
        list.Columns[3].Width = width - list.Columns[0].Width - list.Columns[1].Width - list.Columns[2].Width;
    }

    private static string YesNo(bool value)
    {
        return value ? L("是", "Yes") : L("否", "No");
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private static string L(string chinese, string english)
    {
        return NativeLocalizationService.Text(chinese, english);
    }
}
