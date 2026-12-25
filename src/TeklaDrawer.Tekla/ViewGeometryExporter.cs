using System;
using System.Collections.Generic;
using System.IO;

namespace TeklaDrawer.Tekla
{
    /// <summary>
    /// Captures a live Tekla view into a JSON fixture that Core tests can replay on Linux.
    /// </summary>
    public static class ViewGeometryExporter
    {
        public static ViewGeometry Capture(TeklaAdapter adapter, object teklaView, HashSet<int> memberIds)
        {
            if (adapter == null) throw new ArgumentNullException("adapter");
            return adapter.ReadView(teklaView, memberIds);
        }

        public static void Export(ViewGeometry geometry, string path)
        {
            if (geometry == null) throw new ArgumentNullException("geometry");
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Export path is required.", "path");

            JsonFixtures.SaveViewGeometry(geometry, path);
        }

        public static ViewGeometry Import(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("ViewGeometry fixture was not found.", path);
            return JsonFixtures.LoadViewGeometry(path);
        }

        public static string ExportToString(ViewGeometry geometry)
        {
            return JsonFixtures.SerializeViewGeometry(geometry);
        }
    }
}
