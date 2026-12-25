using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public interface IGeometryRepository
    {
        ViewGeometry ReadView(object teklaView, HashSet<int> memberIds);
    }

    public interface IDrawingWriter
    {
        void CreateDimension(object view, DimensionRow row);
        void CreateSection(object drawing, object sourceView, SectionRequest section, double depth);
        void CreateHoleMark(object view, HoleMark mark);
        void ApplyViewPlan(object view, ViewPlan plan, ScaleChoice scale);
        void Commit();
    }

    public interface IUnitOfWork : IDisposable
    {
        IGeometryRepository Geometry { get; }
        IDrawingWriter Writer { get; }
        void Enqueue(Action action);
        void Commit();
        void Rollback();
    }

    public sealed class UnitOfWork : IUnitOfWork
    {
        private readonly List<Action> _pending = new List<Action>();
        private readonly IDrawingWriter _innerWriter;
        private bool _done;

        public IGeometryRepository Geometry { get; private set; }
        public IDrawingWriter Writer { get; private set; }

        public int PendingCount { get { return _pending.Count; } }
        public bool IsCompleted { get { return _done; } }

        public UnitOfWork(IGeometryRepository geo, IDrawingWriter writer)
        {
            if (geo == null) throw new ArgumentNullException("geo");
            if (writer == null) throw new ArgumentNullException("writer");

            Geometry = geo;
            _innerWriter = writer;
            Writer = new QueuedDrawingWriter(this, writer);
        }

        public void Enqueue(Action action)
        {
            if (action == null) throw new ArgumentNullException("action");
            ThrowIfCompleted();
            _pending.Add(action);
        }

        public void Commit()
        {
            if (_done) return;

            var snapshot = _pending.ToArray();
            _pending.Clear();
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i]();

            _innerWriter.Commit();
            _done = true;
        }

        public void Rollback()
        {
            if (_done) return;
            _pending.Clear();
            _done = true;
        }

        public void Dispose()
        {
            if (!_done) Rollback();
        }

        private void ThrowIfCompleted()
        {
            if (_done)
                throw new InvalidOperationException("Unit of work is already completed.");
        }

        private sealed class QueuedDrawingWriter : IDrawingWriter
        {
            private readonly UnitOfWork _owner;
            private readonly IDrawingWriter _inner;

            public QueuedDrawingWriter(UnitOfWork owner, IDrawingWriter inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public void CreateDimension(object view, DimensionRow row)
            {
                _owner.Enqueue(() => _inner.CreateDimension(view, row));
            }

            public void CreateSection(object drawing, object sourceView, SectionRequest section, double depth)
            {
                _owner.Enqueue(() => _inner.CreateSection(drawing, sourceView, section, depth));
            }

            public void CreateHoleMark(object view, HoleMark mark)
            {
                _owner.Enqueue(() => _inner.CreateHoleMark(view, mark));
            }

            public void ApplyViewPlan(object view, ViewPlan plan, ScaleChoice scale)
            {
                _owner.Enqueue(() => _inner.ApplyViewPlan(view, plan, scale));
            }

            public void Commit()
            {
                _owner.Commit();
            }
        }
    }
}
