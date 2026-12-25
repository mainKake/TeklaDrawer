using System.Collections.Generic;
using System.Text;

namespace TeklaDrawer
{
    public sealed class AssemblyDrawingOutcome
    {
        public int AssemblyId;
        public string Mark;
        public string Name;
        public string Profile;
        public bool DrawingCreated;
        public bool DrawingOpenedExisting;
        public bool Success;
        public string Error;
        public string SheetFormat;
        public string ScaleLabel;
        public bool ShorteningApplied;
        public int DimensionCount;
        public int SectionCount;
        public int HoleMarkCount;
        public DrawingPlan Plan;
        public ViewGeometry Geometry;

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Mark))
                    return Mark;
                if (!string.IsNullOrWhiteSpace(Name))
                    return Name;
                return AssemblyId != 0 ? ("ID " + AssemblyId) : "сборка";
            }
        }
    }

    public sealed class SelectedDrawingBatch
    {
        public bool EmptySelection;
        public string Message;
        public List<AssemblyDrawingOutcome> Assemblies = new List<AssemblyDrawingOutcome>();

        public int SuccessCount
        {
            get
            {
                int count = 0;
                foreach (var item in Assemblies)
                {
                    if (item != null && item.Success)
                        count++;
                }
                return count;
            }
        }
    }

    public static class AssemblyDrawingLog
    {
        public static string FormatOutcome(AssemblyDrawingOutcome outcome)
        {
            if (outcome == null)
                return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("Сборка: " + outcome.DisplayName);
            if (!string.IsNullOrWhiteSpace(outcome.Name) &&
                !string.Equals(outcome.Name, outcome.DisplayName, System.StringComparison.Ordinal))
                sb.AppendLine("Имя: " + outcome.Name);
            sb.AppendLine("Профиль: " + (string.IsNullOrWhiteSpace(outcome.Profile) ? "—" : outcome.Profile));

            if (!outcome.Success)
            {
                sb.AppendLine("Ошибка: " + (string.IsNullOrWhiteSpace(outcome.Error) ? "неизвестная ошибка" : outcome.Error));
                return sb.ToString();
            }

            if (outcome.DrawingCreated)
                sb.AppendLine("Чертёж: создан");
            else if (outcome.DrawingOpenedExisting)
                sb.AppendLine("Чертёж: открыт существующий");
            else
                sb.AppendLine("Чертёж: открыт");

            sb.AppendLine("Формат: " + (string.IsNullOrWhiteSpace(outcome.SheetFormat) ? "—" : outcome.SheetFormat));
            sb.AppendLine("Масштаб: " + (string.IsNullOrWhiteSpace(outcome.ScaleLabel) ? "—" : outcome.ScaleLabel));
            sb.AppendLine("Усечение: " + (outcome.ShorteningApplied ? "да" : "нет"));
            sb.AppendLine("Размеров: " + outcome.DimensionCount);
            sb.AppendLine("Сечений: " + outcome.SectionCount);
            sb.AppendLine("Марок отверстий: " + outcome.HoleMarkCount);

            if (outcome.Plan != null && outcome.Plan.Warnings != null && outcome.Plan.Warnings.Count > 0)
            {
                sb.AppendLine("Предупреждения:");
                foreach (var warning in outcome.Plan.Warnings)
                    sb.AppendLine("  " + warning);
            }

            return sb.ToString();
        }

        public static string FormatBatch(SelectedDrawingBatch batch)
        {
            if (batch == null)
                return string.Empty;
            if (batch.EmptySelection)
                return string.IsNullOrWhiteSpace(batch.Message)
                    ? AssemblySelection.EmptySelectionMessage
                    : batch.Message;

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(batch.Message))
            {
                sb.AppendLine(batch.Message);
                sb.AppendLine();
            }

            for (int i = 0; i < batch.Assemblies.Count; i++)
            {
                if (i > 0)
                    sb.AppendLine();
                sb.Append(FormatOutcome(batch.Assemblies[i]));
            }

            return sb.ToString();
        }

        public static string FormatStatus(SelectedDrawingBatch batch)
        {
            if (batch == null)
                return string.Empty;
            if (batch.EmptySelection)
                return string.IsNullOrWhiteSpace(batch.Message)
                    ? AssemblySelection.EmptySelectionMessage
                    : batch.Message;
            if (!string.IsNullOrWhiteSpace(batch.Message) && batch.Assemblies.Count == 0)
                return batch.Message;

            int total = batch.Assemblies.Count;
            int ok = batch.SuccessCount;
            if (total == 1 && ok == 1)
            {
                var item = batch.Assemblies[0];
                return item.DisplayName + " · " + (item.ScaleLabel ?? "?") + " · " + (item.SheetFormat ?? "?");
            }

            return "Обработано сборок: " + ok + " из " + total;
        }
    }
}
