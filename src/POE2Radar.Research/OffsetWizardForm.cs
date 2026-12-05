using System.Text.Json;
using POE2Radar.Core;

namespace POE2Radar.Research;

internal sealed class OffsetWizardForm : Form
{
    private readonly ProcessHandle _process;
    private readonly MemoryReader _reader;
    private readonly string _offsetsFile;
    private readonly string _progressFile;
    private readonly string _repo;
    private readonly Step[] _steps;
    private readonly Label _title = new() { AutoSize = false, Height = 28, Dock = DockStyle.Top, Font = new Font("Segoe UI", 14f, FontStyle.Bold) };
    private readonly Label _body = new() { AutoSize = false, Height = 120, Dock = DockStyle.Top, Padding = new Padding(0, 8, 0, 8) };
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
    private readonly TextBox _hp = new() { Width = 80 };
    private readonly TextBox _mana = new() { Width = 80 };
    private readonly Panel _hpRow = new() { Height = 32, Dock = DockStyle.Top };
    private readonly Button _read = new() { Text = "Прочитать", Width = 120 };
    private readonly Button _skip = new() { Text = "Пропустить", Width = 120 };
    private readonly Button _prev = new() { Text = "Назад", Width = 90 };
    private readonly Button _reset = new() { Text = "Сбросить", Width = 90 };
    private int _index;
    private Dictionary<string, string> _status = new();
    private bool _busy;

    private sealed record Step(string Id, string Title, string Body, bool NeedsVitals, Func<OffsetWizardForm, List<string>, List<OffsetSync.Field>> Probe);

    public OffsetWizardForm(ProcessHandle process, MemoryReader reader, string offsetsFile, string progressFile)
    {
        _process = process;
        _reader = reader;
        _offsetsFile = offsetsFile;
        _progressFile = progressFile;
        _repo = FindRepo(offsetsFile);
        _steps =
        [
            new("zone", "1. Зона",
                "Зайдите в зону, не в меню персонажа.\n«Прочитать» сверяет цепочку, сущности и карту проходимости. Совпавшие смещения остаются. Съехавшие записываются.",
                false, Zone),
            new("inventory", "2. Инвентарь",
                "Откройте инвентарь. В основной сумке должна лежать хотя бы одна вещь.\nНажмите «Прочитать».",
                false, (f, log) => NeedChain(log) ? WizardProbes.Inventory(f._reader, OffsetSync.LocatedAreaInstance, log) : []),
            new("map", "3. Карта",
                "Откройте обычную карту местности клавишей Tab. Атлас сейчас не нужен.\nНажмите «Прочитать».",
                false, (f, log) => NeedChain(log) ? WizardProbes.Map(f._reader, OffsetSync.LocatedInGameState, log) : []),
            new("atlas", "4. Атлас",
                "Откройте карту атласа и оставьте её открытой.\n«Прочитать» сверит номер панели и сетку узлов. Если они уже верные, файл не меняется. Если съехали — записывает новые.",
                false, (f, log) => NeedChain(log) ? WizardProbes.Atlas(f._reader, OffsetSync.LocatedInGameState, log) : []),
            new("life", "5. Здоровье",
                "Введите текущее здоровье так, как оно показано в игре. Ману можно оставить пустой.\nНажмите «Прочитать».",
                true, Life),
            new("build", "6. Сборка",
                "Все записанные смещения уже в Poe2Offsets.cs.\nНажмите «Прочитать», чтобы пересобрать оверлей в папку Poe2Radar.",
                false, Build),
        ];

        Text = "POE2Radar — проверка смещений";
        Width = 640;
        Height = 560;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        Font = new Font("Segoe UI", 10f);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8) };
        buttons.Controls.AddRange([_read, _skip, _prev, _reset]);
        var hpLabel = new Label { Text = "HP", AutoSize = true, Padding = new Padding(0, 6, 6, 0) };
        var manaLabel = new Label { Text = "Мана", AutoSize = true, Padding = new Padding(12, 6, 6, 0) };
        _hpRow.Controls.Add(hpLabel);
        _hpRow.Controls.Add(_hp);
        _hp.Left = 40;
        _hp.Top = 4;
        _mana.Left = 180;
        _mana.Top = 4;
        manaLabel.Left = 130;
        _hpRow.Controls.Add(manaLabel);
        _hpRow.Controls.Add(_mana);
        Controls.Add(_log);
        Controls.Add(_hpRow);
        Controls.Add(_body);
        Controls.Add(_title);
        Controls.Add(buttons);

        _read.Click += (_, _) => RunCurrent();
        _skip.Click += (_, _) => { SetStatus("skipped"); Go(1); };
        _prev.Click += (_, _) => Go(-1);
        _reset.Click += (_, _) => { _status.Clear(); _index = 0; Save(); ShowStep(); _log.Clear(); };
        LoadProgress();
        ShowStep();
    }

    private bool NeedChain(List<string> log)
    {
        if (OffsetSync.LocatedAreaInstance != 0) return true;
        log.Add("Ищу персонажа в текущей зоне...");
        if (!OffsetSync.Locate(_process, _reader))
        {
            log.Add("Персонаж не найден. Вернитесь на шаг «Зона» и зайдите в игру.");
            return false;
        }
        return true;
    }

    private static List<OffsetSync.Field> Zone(OffsetWizardForm f, List<string> log)
    {
        var prev = Console.Out;
        var sink = new StringWriter();
        Console.SetOut(sink);
        int code;
        try { code = OffsetSync.Run(f._process, f._reader, f._offsetsFile); }
        finally { Console.SetOut(prev); }
        log.Add(sink.ToString().TrimEnd());
        if (code == 1) log.Add("Цепочка не найдена. Зайдите в зону и повторите.");
        return [];
    }

    private static List<OffsetSync.Field> Life(OffsetWizardForm f, List<string> log)
    {
        if (OffsetSync.LocatedLocalPlayer == 0) { log.Add("Сначала выполните шаг «Зона»."); return []; }
        if (!int.TryParse(f._hp.Text.Trim(), out var hp) || hp <= 0) { log.Add("Введите текущее HP числом."); return []; }
        int? mana = int.TryParse(f._mana.Text.Trim(), out var m) && m >= 0 ? m : null;
        return WizardProbes.Life(f._reader, OffsetSync.LocatedLocalPlayer, hp, mana, log);
    }

    private static string FindRepo(string offsetsFile)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(offsetsFile));
        for (var i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "src", "POE2Radar.Overlay", "POE2Radar.Overlay.csproj")))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(offsetsFile)!, "..", "..", ".."));
    }

    private static List<OffsetSync.Field> Build(OffsetWizardForm f, List<string> log)
    {
        var project = Path.Combine(f._repo, "src", "POE2Radar.Overlay", "POE2Radar.Overlay.csproj");
        if (!File.Exists(project))
        {
            log.Add("Файл проекта не найден: " + project);
            throw new InvalidOperationException("build failed");
        }
        log.Add("Сборка запущена, это занимает около минуты.");
        var primary = Path.Combine(f._repo, "Poe2Radar");
        var code = Publish(project, f._repo, primary, log);
        if (code != 0)
        {
            var fallback = Path.Combine(f._repo, "Poe2Radar-new");
            log.Add("Папка Poe2Radar занята запущенной программой. Собираю в Poe2Radar-new.");
            code = Publish(project, f._repo, fallback, log);
            if (code == 0) log.Add("Готово: Poe2Radar-new\\POE2Radar.Overlay.exe. Закройте старый радар перед заменой.");
        }
        else log.Add("Готово. Запускайте Poe2Radar.bat из папки проекта.");
        if (code != 0) throw new InvalidOperationException("build failed");
        return [];
    }

    private static int Publish(string project, string repo, string output, List<string> log)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet",
            $"publish \"{project}\" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o \"{output}\"")
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc == null) { log.Add("Не удалось запустить dotnet."); return 1; }
        var stdout = proc.StandardOutput.ReadToEnd();
        var err = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (!string.IsNullOrWhiteSpace(stdout)) log.Add(stdout.TrimEnd());
        if (!string.IsNullOrWhiteSpace(err)) log.Add(err.TrimEnd());
        return proc.ExitCode;
    }

    private void RunCurrent()
    {
        if (_busy) return;
        _busy = true;
        _read.Enabled = false;
        var step = _steps[_index];
        _log.AppendText($"\r\n--- {step.Title} ---\r\n");
        Task.Run(() =>
        {
            var log = new List<string>();
            List<OffsetSync.Field> fields;
            string? error = null;
            try { fields = step.Probe(this, log); }
            catch (Exception ex) { fields = []; error = ex.Message; }
            var write = "";
            var ok = error == null;
            if (ok && fields.Count > 0)
            {
                var code = OffsetSync.Write(_offsetsFile, fields, out write);
                ok = code != 1;
            }
            else if (ok && step.Id == "zone")
                ok = !log.Exists(l => l.Contains("не найдена", StringComparison.Ordinal));
            else if (ok && step.Id != "build" && fields.Count == 0 && step.Id != "zone")
                ok = false;
            BeginInvoke(() =>
            {
                foreach (var line in log) _log.AppendText(line + "\r\n");
                if (write.Length > 0) _log.AppendText(write + "\r\n");
                if (error != null) _log.AppendText(error + "\r\n");
                if (ok)
                {
                    SetStatus("done");
                    _log.AppendText("Шаг сохранён. Можно закрыть окно и продолжить позже.\r\n");
                    if (_index < _steps.Length - 1) Go(1);
                }
                else _log.AppendText("Ничего не записано. Исправьте действие в игре и нажмите «Прочитать» снова, или «Пропустить».\r\n");
                _busy = false;
                _read.Enabled = true;
            });
        });
    }

    private void Go(int delta)
    {
        _index = Math.Clamp(_index + delta, 0, _steps.Length - 1);
        Save();
        ShowStep();
    }

    private void ShowStep()
    {
        var step = _steps[_index];
        var state = _status.TryGetValue(step.Id, out var s) ? s : "ожидает";
        _title.Text = $"{step.Title}   [{(state == "done" ? "готово" : state == "skipped" ? "пропущено" : "ожидает")}]";
        _body.Text = step.Body;
        _hpRow.Visible = step.NeedsVitals;
        _skip.Enabled = step.Id != "build";
        _prev.Enabled = _index > 0;
        _read.Text = step.Id == "build" ? "Собрать" : "Прочитать";
    }

    private void SetStatus(string value)
    {
        _status[_steps[_index].Id] = value;
        Save();
        ShowStep();
    }

    private void LoadProgress()
    {
        try
        {
            if (!File.Exists(_progressFile)) return;
            var doc = JsonSerializer.Deserialize<ProgressDto>(File.ReadAllText(_progressFile));
            if (doc == null) return;
            _index = Math.Clamp(doc.Index, 0, _steps.Length - 1);
            _status = doc.Status ?? new();
        }
        catch { _status = new(); }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_progressFile)!);
        var json = JsonSerializer.Serialize(new ProgressDto { Index = _index, Status = _status }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_progressFile, json);
    }

    private sealed class ProgressDto
    {
        public int Index { get; set; }
        public Dictionary<string, string>? Status { get; set; }
    }
}
