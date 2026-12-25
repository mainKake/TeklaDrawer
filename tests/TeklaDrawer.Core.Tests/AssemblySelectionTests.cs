using System.Collections.Generic;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class AssemblySelectionTests
    {
        [Fact]
        public void UniqueAssemblyIds_UsesAssemblyDirectly()
        {
            var ids = AssemblySelection.UniqueAssemblyIds(new[]
            {
                new ModelSelectionItem { Kind = ModelSelectionKind.Assembly, ObjectId = 10, AssemblyId = 10 }
            });

            Assert.Equal(new[] { 10 }, ids);
        }

        [Fact]
        public void UniqueAssemblyIds_ResolvesPartToParentAssembly()
        {
            var ids = AssemblySelection.UniqueAssemblyIds(new[]
            {
                new ModelSelectionItem { Kind = ModelSelectionKind.Part, ObjectId = 101, AssemblyId = 10 }
            });

            Assert.Equal(new[] { 10 }, ids);
        }

        [Fact]
        public void UniqueAssemblyIds_DeduplicatesPartsOfTheSameAssembly()
        {
            var ids = AssemblySelection.UniqueAssemblyIds(new[]
            {
                new ModelSelectionItem { Kind = ModelSelectionKind.Part, ObjectId = 101, AssemblyId = 10 },
                new ModelSelectionItem { Kind = ModelSelectionKind.Part, ObjectId = 102, AssemblyId = 10 },
                new ModelSelectionItem { Kind = ModelSelectionKind.Assembly, ObjectId = 10, AssemblyId = 10 },
                new ModelSelectionItem { Kind = ModelSelectionKind.Part, ObjectId = 201, AssemblyId = 20 }
            });

            Assert.Equal(new[] { 10, 20 }, ids);
        }

        [Fact]
        public void UniqueAssemblyIds_IgnoresObjectsWithoutAssembly()
        {
            var ids = AssemblySelection.UniqueAssemblyIds(new[]
            {
                new ModelSelectionItem { Kind = ModelSelectionKind.Other, ObjectId = 5 },
                new ModelSelectionItem { Kind = ModelSelectionKind.Part, ObjectId = 7, AssemblyId = 0 },
                null
            });

            Assert.Empty(ids);
            Assert.True(AssemblySelection.IsEmpty(new ModelSelectionItem[0]));
        }

        [Fact]
        public void EmptySelectionMessage_IsTheOwnerFacingRussianPrompt()
        {
            Assert.Equal("Выберите балку или сборку в модели Tekla.", AssemblySelection.EmptySelectionMessage);
            Assert.Equal(
                "Не удалось создать сборочный чертёж — проверьте нумерацию сборки в Tekla.",
                AssemblySelection.CreateFailedMessage);
        }

        [Fact]
        public void FormatBatch_EmptySelection_ReturnsPrompt()
        {
            var batch = new SelectedDrawingBatch
            {
                EmptySelection = true,
                Message = AssemblySelection.EmptySelectionMessage
            };

            Assert.Equal(AssemblySelection.EmptySelectionMessage, AssemblyDrawingLog.FormatBatch(batch));
            Assert.Equal(AssemblySelection.EmptySelectionMessage, AssemblyDrawingLog.FormatStatus(batch));
        }

        [Fact]
        public void FormatOutcome_CreatedDrawing_IncludesMarkProfileScaleAndCounts()
        {
            var outcome = new AssemblyDrawingOutcome
            {
                AssemblyId = 10,
                Mark = "Б1",
                Name = "Балка",
                Profile = "I30K1",
                DrawingCreated = true,
                Success = true,
                SheetFormat = "A3",
                ScaleLabel = "1:10",
                ShorteningApplied = true,
                DimensionCount = 6,
                SectionCount = 2,
                HoleMarkCount = 3
            };

            var text = AssemblyDrawingLog.FormatOutcome(outcome);

            Assert.Contains("Сборка: Б1", text);
            Assert.Contains("Профиль: I30K1", text);
            Assert.Contains("Чертёж: создан", text);
            Assert.Contains("Формат: A3", text);
            Assert.Contains("Масштаб: 1:10", text);
            Assert.Contains("Усечение: да", text);
            Assert.Contains("Размеров: 6", text);
            Assert.Contains("Сечений: 2", text);
            Assert.Contains("Марок отверстий: 3", text);
        }

        [Fact]
        public void FormatOutcome_ExistingDrawing_NotesThatItWasOpened()
        {
            var outcome = new AssemblyDrawingOutcome
            {
                Mark = "Б2",
                Profile = "20K1",
                DrawingOpenedExisting = true,
                Success = true,
                SheetFormat = "A2",
                ScaleLabel = "1:10",
                DimensionCount = 4,
                SectionCount = 1,
                HoleMarkCount = 0
            };

            var text = AssemblyDrawingLog.FormatOutcome(outcome);
            Assert.Contains("Чертёж: открыт существующий", text);
        }

        [Fact]
        public void FormatOutcome_FailedCreate_ShowsNumberingHint()
        {
            var outcome = new AssemblyDrawingOutcome
            {
                Mark = "Б3",
                Success = false,
                Error = AssemblySelection.CreateFailedMessage
            };

            var text = AssemblyDrawingLog.FormatOutcome(outcome);
            Assert.Contains(AssemblySelection.CreateFailedMessage, text);
        }

        [Fact]
        public void FormatStatus_MultipleAssemblies_ReportsSuccessRatio()
        {
            var batch = new SelectedDrawingBatch();
            batch.Assemblies.Add(new AssemblyDrawingOutcome { Success = true, Mark = "Б1" });
            batch.Assemblies.Add(new AssemblyDrawingOutcome { Success = false, Mark = "Б2" });

            Assert.Equal("Обработано сборок: 1 из 2", AssemblyDrawingLog.FormatStatus(batch));
        }
    }
}
