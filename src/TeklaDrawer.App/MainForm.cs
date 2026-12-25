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
        private readonly AccentButton _planFixtureButton;
        private readonly AccentButton _planActiveButton;
        private readonly AccentButton _applyButton;
        private DrawingPlan _lastPlan;
        private ViewGeometry _lastGeometry;
        private DrawingRules _rules;

        public MainForm()
        {
            Text = "TeklaDrawer — планировщик КМД";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(720, 520);
            Size = new Size(860, 620);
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
                Text = "Готово. Правила: " + _rules.Name,
                AutoSize = true,
                ForeColor = Theme.Muted,
                Location = new Point(22, 52)
            };

            _planFixtureButton = new AccentButton
            {
                Text = "Спланировать фикстуру",
                Width = 220,
                Location = new Point(20, 88)
            };
            _planFixtureButton.Click += OnPlanFixture;

            _planActiveButton = new AccentButton
            {
                Text = "Считать активный вид",
                Width = 220,
                Location = new Point(252, 88)
            };
            _planActiveButton.Click += OnPlanActiveView;

            _applyButton = new AccentButton
            {
                Text = "Применить к чертежу",
                Width = 220,
                Location = new Point(484, 88)
            };
            _applyButton.Click += OnApply;

            _log = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.Field,
                ForeColor = Theme.White,
                BorderStyle = BorderStyle.None,
                Location = new Point(20, 140),
                Size = new Size(800, 420),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            Controls.Add(title);
            Controls.Add(_status);
            Controls.Add(_planFixtureButton);
            Controls.Add(_planActiveButton);
            Controls.Add(_applyButton);
            Controls.Add(_log);
        }

        private void OnPlanFixture(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = "JSON fixtures (*.json)|*.json|All files (*.*)|*.*";
                dialog.Title = "Выберите ViewGeometry JSON";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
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
                }
                catch (Exception ex)
                {
                    ShowError(ex);
                }
            }
        }

        private void OnPlanActiveView(object sender, EventArgs e)
        {
            try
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

                object firstView = null;
                var views = drawing.GetSheet().GetAllViews();
                while (views.MoveNext())
                {
                    firstView = views.Current;
                    break;
                }

                if (firstView == null)
                {
                    SetStatus("На чертеже нет видов.");
                    return;
                }

                _lastGeometry = adapter.ReadView(firstView, null);
                RunPlanner(_lastGeometry, "Активный вид Tekla");
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void OnApply(object sender, EventArgs e)
        {
            if (_lastPlan == null)
            {
                SetStatus("Сначала постройте план.");
                return;
            }

            try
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

                object firstView = null;
                var views = drawing.GetSheet().GetAllViews();
                while (views.MoveNext())
                {
                    firstView = views.Current;
                    break;
                }

                using (var uow = new UnitOfWork(adapter, adapter))
                {
                    var frontPlan = _lastPlan.Views.Find(v => v.Role == "Front") ?? (_lastPlan.Views.Count > 0 ? _lastPlan.Views[0] : null);
                    uow.Writer.ApplyViewPlan(firstView, frontPlan, _lastPlan.Scale);
                    foreach (var row in _lastPlan.Dimensions)
                        uow.Writer.CreateDimension(firstView, row);
                    foreach (var mark in _lastPlan.HoleMarks)
                        uow.Writer.CreateHoleMark(firstView, mark);
                    foreach (var section in _lastPlan.Sections)
                        uow.Writer.CreateSection(drawing, firstView, section, _rules.SectionDepthMm);
                    uow.Commit();
                }

                SetStatus("План применён к активному чертежу.");
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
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
