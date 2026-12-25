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
        void Commit();
    }

    public interface IUnitOfWork : IDisposable
    {
        IGeometryRepository Geometry { get; }
        IDrawingWriter Writer { get; }
        void Commit();
        void Rollback();
    }

    public sealed class UnitOfWork : IUnitOfWork
    {
        private readonly List<Action> _pending = new List<Action>();
        private bool _done;

        public IGeometryRepository Geometry { get; private set; }
        public IDrawingWriter Writer { get; private set; }

        public UnitOfWork(IGeometryRepository geo, IDrawingWriter writer)
        {
            Geometry = geo;
            Writer = writer;
        }

        public void Commit()
        {
            if (_done) return;
            foreach (var a in _pending) a();
            _pending.Clear();
            _done = true;
        }

        public void Rollback()
        {
            _pending.Clear();
            _done = true;
        }

        public void Dispose()
        {
            if (!_done) Rollback();
        }

        internal void Enqueue(Action action) { _pending.Add(action); }
    }
}
