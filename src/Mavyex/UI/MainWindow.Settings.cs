using System.Windows;
using System.Windows.Controls;
using Mavyex.Core;
using Mavyex.Services;
using static Mavyex.UI.Forms;

namespace Mavyex.UI;

/// <summary>The settings dialogs (F4 editor, FTP servers), built into the overlay card by OpenDialog.</summary>
public sealed partial class MainWindow
{
    /// <summary>What OpenDialog hands a dialog builder: the card and its content, the first (focused) text box, and the
    /// OK / Cancel buttons (OK runs the action).</summary>
    private sealed record DialogKit(Border Card, StackPanel Stack, Func<string, TextBox> FirstField, Action<Action> OkCancel);

    /// <summary>Focuses an element after everything OpenDialog scheduled (the first field / OK button).</summary>
    private void FocusLater(UIElement? el)
    {
        if (el != null) Dispatcher.BeginInvoke(() => el.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private const double BrowseWidth = 76;

    /// <summary>"Browse…" for a program: picks an .exe / .cmd / .bat into <paramref name="target"/>.</summary>
    private Button BrowseProgram(TextBox target)
    {
        var b = new Button { Content = "Browse…", Width = BrowseWidth, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 2, 6, 4) };
        b.Click += (_, _) =>
        {
            var pick = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose the editor program",
                Filter = "Programs (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|All files (*.*)|*.*",
            };
            try
            {
                var cur = Editor.ResolveProgram(target.Text.Trim().Trim('"'));
                if (Path.GetDirectoryName(cur) is { Length: > 0 } d && Directory.Exists(d)) pick.InitialDirectory = d;
            }
            catch { }
            if (pick.ShowDialog(this) == true) target.Text = pick.FileName;
        };
        return b;
    }

    // ------------------------------------------------------------------ F4 editor

    private void BuildEditorDialog(EditorDialog ed, DialogKit kit)
    {
        kit.Card.Width = 720;
        var stack = kit.Stack;
        stack.Children.Add(Label("Text files", strong: true));
        stack.Children.Add(Label("Every text file (any extension) opens in this program. Empty = Notepad.", weak: true));
        var prog = Bind(kit.FirstField(ed.Program), s => ed.Program = s, "notepad");
        var args = Box(ed.Args, s => ed.Args = s, "{file}");
        stack.Children.Add(Row((Label("Program"), Px(80)), (prog, Star), (BrowseProgram(prog), Px(BrowseWidth + 6))));
        stack.Children.Add(Row((Label("Arguments"), Px(80)), (args, Star)));
        stack.Children.Add(Label("Placeholders {file} {dir} {line}; the file is added at the end when {file} is missing.  e.g. Notepad++: -n{line} {file}", weak: true));

        var head = Label("Overrides per extension", strong: true);
        head.Margin = new Thickness(0, 12, 0, 4);
        stack.Children.Add(head);
        stack.Children.Add(Label("Checked first, top to bottom; also for files that are not text (e.g. svg, png). * = every file. " +
                                 "Other non-text files use the Windows \"Edit\" action of their type.", weak: true));
        var focus = new EditableList<EditorRule>
        {
            Items = ed.Rules,
            Columns = [("Extensions", Px(130)), ("Program", Star), ("", Px(BrowseWidth + 6)), ("Arguments", Px(170))],
            Cells = r =>
            {
                var rp = Box(r.Program, s => r.Program = s, "program.exe");
                return [Box(r.Exts, s => r.Exts = s, "md, txt"), rp, BrowseProgram(rp), Box(r.Args, s => r.Args = s, "{file}")];
            },
            Create = () => new EditorRule(),
            AddText = "+ Add override",
            RemoveTip = "Remove this override",
            Header = t => Label(t, weak: true),
            Rebuild = OpenDialog,
            GetFocus = () => ed.FocusRule,
            SetFocus = i => ed.FocusRule = i,
        }.AddTo(stack);
        kit.OkCancel(() =>
        {
            Store.EditorProgram = ed.Program.Trim();
            Store.EditorArgs = ed.Args.Trim();
            Store.EditorOverrides = ed.Rules
                .Select(r => new EditorRule { Exts = r.Exts.Trim(), Program = r.Program.Trim(), Args = r.Args.Trim() })
                .Where(r => r.Exts.Length > 0 && r.Program.Length > 0).ToList();
            Store.Save();
            Say("Editor settings saved – F4 now uses them");
            CloseDialog();
            Render();
        });
        FocusLater(focus);
    }

    // ------------------------------------------------------------------ FTP servers

    private void BuildFtpDialog(FtpDialog fd, DialogKit kit)
    {
        kit.Card.Width = 760;
        kit.Stack.Children.Add(Label("Servers are listed at ftp: (palette → \"FTP: servers\") and can be typed as ftp://name/path. " +
                                     "URL: ftp://host[:port][/start/folder], ftps://… for TLS. Passwords are kept in the Windows Credential Manager.", weak: true));
        var focus = new EditableList<FtpSiteEdit>
        {
            Items = fd.Rows,
            Columns = [("Name", Px(140)), ("URL", Star), ("User", Px(140)), ("Password", Px(140))],
            Cells = r =>
            [
                Box(r.Name, s => r.Name = s, "my-server"),
                Box(r.Url, s => r.Url = s, "ftp://host[:port][/folder]"),
                Box(r.User, s => r.User = s, "anonymous"),
                PasswordField(r),
            ],
            Create = () => new FtpSiteEdit { Url = "ftp://" },
            AddText = "+ Add server",
            RemoveTip = "Remove this server",
            Header = t => Label(t, weak: true),
            MaxHeight = 300,
            Rebuild = OpenDialog,
            GetFocus = () => fd.FocusRow,
            SetFocus = i => fd.FocusRow = i,
        }.AddTo(kit.Stack);
        kit.OkCancel(() =>
        {
            var (sites, err) = FtpSettings.Save(fd.Rows, Store.FtpSites, WindowsCredentialStore.Instance);
            if (sites == null)
            {
                Say($"⚠ {err}");
                Render();
                return;
            }
            Store.FtpSites = sites;
            Store.Save();
            Ftp.SetSites(sites);
            Say(sites.Count == 0 ? "FTP servers saved" : "FTP servers saved – open them at ftp:");
            CloseDialog();
            Render();
        });
        FocusLater(focus);
    }

    /// <summary>A password box: empty keeps the saved password (hint "saved"), typing replaces it.</summary>
    private static PasswordBox PasswordField(FtpSiteEdit r)
    {
        var pw = new PasswordBox { Height = 28, Margin = new Thickness(0, 2, 6, 4), ToolTip = "Leave empty to keep the saved password" };
        string Hint() => r.Password is { Length: > 0 } ? "" : r.HasPassword ? "•••••• (saved)" : "";
        if (r.Password != null) pw.Password = r.Password;
        pw.Tag = Hint();
        pw.PasswordChanged += (_, _) =>
        {
            r.Password = pw.Password.Length > 0 ? pw.Password : null;
            pw.Tag = Hint();
        };
        return pw;
    }
}
