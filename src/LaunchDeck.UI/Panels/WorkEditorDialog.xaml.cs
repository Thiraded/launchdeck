using System.IO;
using System.Windows;
using LaunchDeck.Core.Tasks;
using Microsoft.Win32;

namespace LaunchDeck.UI.Panels;

public partial class WorkEditorDialog : DeckPanelWindow
{
    private readonly WorkItem? _editing;
    private readonly Func<string, string> _slugGenerator;
    private readonly Action? _onModalStart;
    private readonly Action? _onModalEnd;

    public event EventHandler<WorkItem>? WorkSaved;

    public WorkEditorDialog(
        Func<string, string> slugGenerator,
        WorkItem? editing = null,
        Action? onModalStart = null,
        Action? onModalEnd = null)
    {
        _slugGenerator = slugGenerator;
        _editing = editing;
        _onModalStart = onModalStart;
        _onModalEnd = onModalEnd;
        InitializeComponent();

        if (_editing is not null)
        {
            PanelTitle = $"Edit {_editing.Label}";
            PanelSubtitle = $"ID: {_editing.Id}";
            PanelGlyph = "\uE70F";
            LabelBox.Text = _editing.Label;

            var resolved = TaskManifest.ResolveWorkCommand(_editing);
            DirBox.Text = resolved.WorkingDirectory;
            if (resolved.IsTerminalWork)
            {
                TypeTerminalRadio.IsChecked = true;
                CmdBox.Text = resolved.TerminalCommand ?? string.Empty;
            }
            else if (resolved.AppCommands.Count > 0)
            {
                TypeAppRadio.IsChecked = true;
                CmdBox.Text = string.Join(" & ", resolved.AppCommands);
            }
        }

        BrowseBtn.Click += (_, _) => BrowseFolder();
        CancelBtn.Click += (_, _) => RequestClose();
        SaveBtn.Click += (_, _) => Save();
        Loaded += (_, _) => LabelBox.Focus();
    }

    private void BrowseFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select project / working directory"
        };
        if (Directory.Exists(DirBox.Text))
        {
            dlg.InitialDirectory = DirBox.Text;
        }

        _onModalStart?.Invoke();
        try
        {
            if (dlg.ShowDialog(this) == true)
            {
                DirBox.Text = dlg.FolderName;
            }
        }
        finally
        {
            _onModalEnd?.Invoke();
            Activate();
        }
    }

    private void Save()
    {
        string label = LabelBox.Text.Trim();
        string dir = DirBox.Text.Trim();
        string cmd = CmdBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(label))
        {
            ErrorText.Text = "Please enter a Work Name.";
            LabelBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(cmd))
        {
            ErrorText.Text = "Please enter a Command to run.";
            CmdBox.Focus();
            return;
        }

        var steps = new List<WorkStep>();
        if (!string.IsNullOrWhiteSpace(dir))
        {
            steps.Add(new WorkStep { Type = "terminal", Cmd = $"cd /d \"{dir}\"" });
        }

        bool isApp = TypeAppRadio.IsChecked == true;
        steps.Add(new WorkStep
        {
            Type = isApp ? "app" : "terminal",
            Cmd = cmd
        });

        var result = new WorkItem
        {
            Id = _editing?.Id ?? _slugGenerator(label),
            Label = label,
            Group = _editing?.Group,
            Icon = _editing?.Icon,
            Match = string.IsNullOrWhiteSpace(dir) ? _editing?.Match : dir,
            Hotkey = _editing?.Hotkey,
            Log = _editing?.Log,
            Vars = _editing?.Vars,
            Steps = steps
        };

        WorkSaved?.Invoke(this, result);
        RequestClose();
    }
}
