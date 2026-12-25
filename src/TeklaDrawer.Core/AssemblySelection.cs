using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public enum ModelSelectionKind
    {
        Other = 0,
        Part = 1,
        Assembly = 2
    }

    /// <summary>
    /// Tekla-free snapshot of one selected model object.
    /// For a part, <see cref="AssemblyId"/> is the parent assembly identifier.
    /// </summary>
    public sealed class ModelSelectionItem
    {
        public ModelSelectionKind Kind;
        public int ObjectId;
        public int AssemblyId;
    }

    /// <summary>
    /// Resolves a mixed Tekla model selection (assemblies and parts) into unique assembly ids.
    /// </summary>
    public static class AssemblySelection
    {
        public const string EmptySelectionMessage = "Выберите балку или сборку в модели Tekla.";
        public const string CreateFailedMessage = "Не удалось создать сборочный чертёж — проверьте нумерацию сборки в Tekla.";
        public const string ModelDisconnectedMessage = "Tekla Structures 2020 не подключена.";
        public const string DrawingDisconnectedMessage = "Редактор чертежей Tekla Structures 2020 не подключен.";
        public const string NoFrontViewMessage = "На чертеже нет видов.";

        public static List<int> UniqueAssemblyIds(IEnumerable<ModelSelectionItem> items)
        {
            var ids = new List<int>();
            if (items == null)
                return ids;

            var seen = new HashSet<int>();
            foreach (var item in items)
            {
                if (item == null)
                    continue;

                int assemblyId = 0;
                if (item.Kind == ModelSelectionKind.Assembly)
                    assemblyId = item.ObjectId != 0 ? item.ObjectId : item.AssemblyId;
                else if (item.Kind == ModelSelectionKind.Part)
                    assemblyId = item.AssemblyId;

                if (assemblyId == 0 || !seen.Add(assemblyId))
                    continue;

                ids.Add(assemblyId);
            }

            return ids;
        }

        public static bool IsEmpty(IEnumerable<ModelSelectionItem> items)
        {
            return UniqueAssemblyIds(items).Count == 0;
        }
    }
}
