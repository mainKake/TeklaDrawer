using System;
using System.Collections.Generic;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class UnitOfWorkTests
    {
        [Fact]
        public void Commit_ExecutesEnqueuedOperationsThenWriterCommit()
        {
            var writer = new FakeWriter();
            var geo = new FakeGeometry();
            var log = new List<string>();

            using (var uow = new UnitOfWork(geo, writer))
            {
                uow.Enqueue(() => log.Add("a"));
                uow.Enqueue(() => log.Add("b"));
                Assert.Equal(2, uow.PendingCount);

                uow.Commit();

                Assert.Equal(new[] { "a", "b" }, log);
                Assert.Equal(1, writer.CommitCount);
                Assert.Equal(0, uow.PendingCount);
                Assert.True(uow.IsCompleted);
            }
        }

        [Fact]
        public void WriterCalls_AreQueuedUntilCommit()
        {
            var writer = new FakeWriter();
            using (var uow = new UnitOfWork(new FakeGeometry(), writer))
            {
                uow.Writer.CreateDimension(null, new DimensionRow { Kind = "C" });
                uow.Writer.CreateSection(null, null, new SectionRequest { Position = 100 }, 200);

                Assert.Empty(writer.Dimensions);
                Assert.Empty(writer.Sections);
                Assert.Equal(2, uow.PendingCount);

                uow.Commit();

                Assert.Single(writer.Dimensions);
                Assert.Single(writer.Sections);
                Assert.Equal(1, writer.CommitCount);
            }
        }

        [Fact]
        public void Rollback_DropsPendingOperationsAndSkipsWriterCommit()
        {
            var writer = new FakeWriter();
            var ran = false;

            using (var uow = new UnitOfWork(new FakeGeometry(), writer))
            {
                uow.Enqueue(() => ran = true);
                uow.Writer.CreateDimension(null, new DimensionRow());
                uow.Rollback();

                Assert.False(ran);
                Assert.Empty(writer.Dimensions);
                Assert.Equal(0, writer.CommitCount);
                Assert.Equal(0, uow.PendingCount);
                Assert.True(uow.IsCompleted);
            }
        }

        [Fact]
        public void Dispose_WithoutCommit_RollsBack()
        {
            var writer = new FakeWriter();
            var ran = false;
            var uow = new UnitOfWork(new FakeGeometry(), writer);
            uow.Enqueue(() => ran = true);
            uow.Dispose();

            Assert.False(ran);
            Assert.Equal(0, writer.CommitCount);
            Assert.True(uow.IsCompleted);
        }

        [Fact]
        public void Enqueue_AfterCommit_Throws()
        {
            using (var uow = new UnitOfWork(new FakeGeometry(), new FakeWriter()))
            {
                uow.Commit();
                Assert.Throws<InvalidOperationException>(() => uow.Enqueue(() => { }));
            }
        }

        [Fact]
        public void Commit_IsIdempotent()
        {
            var writer = new FakeWriter();
            using (var uow = new UnitOfWork(new FakeGeometry(), writer))
            {
                uow.Enqueue(() => { });
                uow.Commit();
                uow.Commit();
                Assert.Equal(1, writer.CommitCount);
            }
        }

        private sealed class FakeGeometry : IGeometryRepository
        {
            public ViewGeometry ReadView(object teklaView, HashSet<int> memberIds)
            {
                return new ViewGeometry();
            }
        }

        private sealed class FakeWriter : IDrawingWriter
        {
            public List<DimensionRow> Dimensions { get; } = new List<DimensionRow>();
            public List<SectionRequest> Sections { get; } = new List<SectionRequest>();
            public int CommitCount { get; private set; }

            public void CreateDimension(object view, DimensionRow row)
            {
                Dimensions.Add(row);
            }

            public void CreateSection(object drawing, object sourceView, SectionRequest section, double depth)
            {
                Sections.Add(section);
            }

            public void CreateHoleMark(object view, HoleMark mark)
            {
            }

            public void ApplyViewPlan(object view, ViewPlan plan, ScaleChoice scale)
            {
            }

            public void Commit()
            {
                CommitCount++;
            }
        }
    }
}
