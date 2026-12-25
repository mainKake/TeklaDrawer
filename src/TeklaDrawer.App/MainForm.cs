using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using TeklaDrawer.Tekla;

namespace TeklaDrawer
{
    public sealed class MainForm : Form
    {
        private readonly Label _status;
        private readonly TextBox _log;
        private readonly AccentButton _createButton;
        private readonly AccentButton _planFixtureButton;
        private readonly AccentButton _planActiveButton;
        private readonly AccentButton _applyButton;
        private DrawingPlan _lastPlan;
        private ViewGeometry _lastGeometry;
        private DrawingRules _rules;
        private bool _busy;

        public MainForm()
        {
            Text = "TeklaDrawer — планировщик КМД";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(760, 560);
            Size = new Size(900, 660);
            BackColor = Theme.Background;
            ForeColor = Theme.White;
            Font = new Font("Segoe UI", 10F);

            _rules = LoadRules();

            var title = new Label
            {
                Text = "Балки КМД · Tekla Structures 2020",
                AutoSize = true,
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Theme.White,
                Location = new Point(20, 18)
            };

            _status = new Label
            {
                Text = "Выберите балку или сборку в модели и нажмите «Создать и образмерить чертёж». Правила: " + _rules.Name,
                AutoSize = true,
                ForeColor = Theme.Muted,
                Location = new Point(22, 52)
            };

            _createButton = new AccentButton
            {
                Text = "Создать и образмерить чертёж",
                Width = 840,
                Height = 44,
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                Location = new Point(20, 84),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _createButton.Click += OnCreateAndDimension;

            var secondaryCaption = new Label
            {
                Text = "Дополнительно",
                AutoSize = true,
                ForeColor = Theme.Muted,
                Location = new Point(22, 140)
            };

            _planActiveButton = CreateSecondaryButton("Считать активный вид", 20, 164);
            _planActiveButton.Click += OnPlanActiveView;

            _applyButton = CreateSecondaryButton("Применить к активному чертежу", 252, 164);
            _applyButton.Click += OnApply;

            _planFixtureButton = CreateSecondaryButton("Спланировать фикстуру", 484, 164);
            _planFixtureButton.Click += OnPlanFixture;

            _log = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.Field,
                ForeColor = Theme.White,
                BorderStyle = BorderStyle.None,
                Location = new Point(20, 216),
                Size = new Size(840, 380),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            Controls.Add(title);
            Controls.Add(_status);
            Controls.Add(_createButton);
            Controls.Add(secondaryCaption);
            Controls.Add(_planActiveButton);
            Controls.Add(_applyButton);
            Controls.Add(_planFixtureButton);
            Controls.Add(_log);
        }

        private static AccentButton CreateSecondaryButton(string text, int x, int y)
        {
            return new AccentButton
            {
                Text = text,
                Width = 220,
                Height = 32,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                BackColor = Theme.Surface,
                Location = new Point(x, y)
            };
        }

        private void OnCreateAndDimension(object sender, EventArgs e)
        {
            RunBusy(() =>
            {
                var adapter = new TeklaAdapter();
                var batch = adapter.CreateAndDimensionSelected(_rules);
                _log.Text = AssemblyDrawingLog.FormatBatch(batch);
                SetStatus(AssemblyDrawingLog.FormatStatus(batch));

                if (batch.Assemblies.Count > 0)
                {
                    var last = batch.Assemblies[batch.Assemblies.Count - 1];
                    if (last != null)
                    {
                        _lastPlan = last.Plan;
                        _lastGeometry = last.Geometry;
                    }
                }
            });
        }

        private void OnPlanFixture(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = "JSON fixtures (*.json)|*.json|All files (*.*)|*.*";
                dialog.Title = "Выберите ViewGeometry JSON";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                RunBusy(() =>
                {
                    var json = File.ReadAllText(dialog.FileName);
                    if (json.IndexOf("\"assembly\"", StringComparison.Ordinal) >= 0 &&
                        json.IndexOf("\"views\"", StringComparison.Ordinal) >= 0)
                    {
                        var beam = Km2ExportLoader.ParseBeam(json);
                        _lastGeometry = beam.Front;
                        var planner = new DrawingPlanner(_rules);
                        _lastPlan = planner.PlanBeam(beam);
                        _log.Text = FormatPlan("12КМ2: " + Path.GetFileName(dialog.FileName), _lastPlan);
                        SetStatus("12КМ2 · масштаб " + (_lastPlan.Scale != null ? _lastPlan.Scale.Label : "?"));
                        return;
                    }

                    _lastGeometry = JsonFixtures.DeserializeViewGeometry(json);
                    RunPlanner(_lastGeometry, "Фикстура: " + Path.GetFileName(dialog.FileName));
                });
            }
        }

        private void OnPlanActiveView(object sender, EventArgs e)
        {
            RunBusy(() =>
            {
                var adapter = new TeklaAdapter();
                if (!adapter.IsDrawingConnected)
                {
                    SetStatus("Tekla Structures 2020 не подключена.");
                    return;
                }

                var drawing = adapter.GetActiveDrawing();
                if (drawing == null)
                {
                    SetStatus("Нет активного чертежа.");
                    return;
                }

                var frontView = adapter.FindFrontView(drawing);
                if (frontView == null)
                {
                    SetStatus("На чертеже нет видов.");
                    return;
                }

                _lastGeometry = adapter.ReadView(frontView, (System.Collections.Generic.HashSet<int>)null);
                RunPlanner(_lastGeometry, "Активный вид Tekla");
            });
        }

        private void OnApply(object sender, EventArgs e)
        {
            if (_lastPlan == null)
            {
                SetStatus("Сначала постройте план.");
                return;
            }

            RunBusy(() =>
            {
                var adapter = new TeklaAdapter();
                if (!adapter.IsDrawingConnected)
                {
                    SetStatus("Tekla Structures 2020 не подключена.");
                    return;
                }

                var drawing = adapter.GetActiveDrawing();
                if (drawing == null)
                {
                    SetStatus("Нет активного чертежа.");
                    return;
                }

                var frontView = adapter.FindFrontView(drawing);
                if (frontView == null)
                {
                    SetStatus("На чертеже нет видов.");
                    return;
                }

                adapter.ApplyPlan(drawing, frontView, _lastPlan, _rules);
                SetStatus("План применён к активному чертежу.");
            });
        }

        private void RunPlanner(ViewGeometry geometry, string source)
        {
            var planner = new DrawingPlanner(_rules);
            _lastPlan = planner.Plan(geometry);
            _log.Text = FormatPlan(source, _lastPlan);
            SetStatus(source + " · масштаб " + (_lastPlan.Scale != null ? _lastPlan.Scale.Label : "?"));
        }

        private static string FormatPlan(string source, DrawingPlan plan)
        {
            var sb = new StringBuilder();
            sb.AppendLine(source);
            sb.AppendLine("Формат: " + plan.SheetFormat);
            sb.AppendLine("Масштаб: " + (plan.Scale != null ? plan.Scale.Label : "—"));
            sb.AppendLine("Усечение: " + (plan.ShorteningApplied ? "да" : "нет"));
            sb.AppendLine("Главные детали: " + string.Join(", ", plan.MainPartPositions));
            sb.AppendLine("Размеров: " + plan.Dimensions.Count);
            sb.AppendLine("Сечений: " + plan.Sections.Count);
            sb.AppendLine("Марок отверстий: " + plan.HoleMarks.Count);
            sb.AppendLine();

            foreach (var mark in plan.HoleMarks)
                sb.AppendLine("  " + mark.Text);

            if (plan.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Предупреждения:");
                foreach (var warning in plan.Warnings)
                    sb.AppendLine("  " + warning);
            }

            return sb.ToString();
        }

        private DrawingRules LoadRules()
        {
            var candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets", "kmd-beam-v1.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kmd-beam-v1.json")
            };

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                    return DrawingRules.Load(path);
            }

            return DrawingRules.DefaultBeamV1();
        }

        private void RunBusy(Action action)
        {
            if (_busy)
                return;

            _busy = true;
            SetButtonsEnabled(false);
            UseWaitCursor = true;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
            finally
            {
                UseWaitCursor = false;
                SetButtonsEnabled(true);
                _busy = false;
            }
        }

        private void SetButtonsEnabled(bool enabled)
        {
            _createButton.Enabled = enabled;
            _planFixtureButton.Enabled = enabled;
            _planActiveButton.Enabled = enabled;
            _applyButton.Enabled = enabled;
        }

        private void SetStatus(string text)
        {
            _status.Text = text;
        }

        private void ShowError(Exception ex)
        {
            SetStatus(ex.Message);
            _log.Text = ex.ToString();
        }
    }
}
