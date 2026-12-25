using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeklaDrawer
{
    public static class JsonFixtures
    {
        public static readonly JsonSerializerOptions Options = CreateOptions();

        public static string SerializeViewGeometry(ViewGeometry geometry)
        {
            if (geometry == null) throw new ArgumentNullException("geometry");
            return JsonSerializer.Serialize(geometry, Options);
        }

        public static ViewGeometry DeserializeViewGeometry(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("JSON is empty.", "json");

            var geometry = JsonSerializer.Deserialize<ViewGeometry>(json, Options);
            if (geometry == null)
                throw new InvalidOperationException("Failed to deserialize ViewGeometry.");
            EnsureViewLists(geometry);
            return geometry;
        }

        public static string SerializeDrawingPlan(DrawingPlan plan)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            return JsonSerializer.Serialize(plan, Options);
        }

        public static DrawingPlan DeserializeDrawingPlan(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("JSON is empty.", "json");

            var plan = JsonSerializer.Deserialize<DrawingPlan>(json, Options);
            if (plan == null)
                throw new InvalidOperationException("Failed to deserialize DrawingPlan.");
            EnsurePlanLists(plan);
            return plan;
        }

        public static void SaveViewGeometry(ViewGeometry geometry, string path)
        {
            Write(path, SerializeViewGeometry(geometry));
        }

        public static ViewGeometry LoadViewGeometry(string path)
        {
            return DeserializeViewGeometry(Read(path));
        }

        public static void SaveDrawingPlan(DrawingPlan plan, string path)
        {
            Write(path, SerializeDrawingPlan(plan));
        }

        public static DrawingPlan LoadDrawingPlan(string path)
        {
            return DeserializeDrawingPlan(Read(path));
        }

        private static JsonSerializerOptions CreateOptions()
        {
            var options = new JsonSerializerOptions();
            options.WriteIndented = true;
            options.IncludeFields = true;
            options.PropertyNameCaseInsensitive = true;
            options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }

        private static void EnsureViewLists(ViewGeometry geometry)
        {
            if (geometry.Parts == null) geometry.Parts = new System.Collections.Generic.List<PartInfo>();
            if (geometry.Bolts == null) geometry.Bolts = new System.Collections.Generic.List<BoltInfo>();
            if (geometry.MainPartIds == null) geometry.MainPartIds = new System.Collections.Generic.List<int>();
        }

        private static void EnsurePlanLists(DrawingPlan plan)
        {
            if (plan.Dimensions == null) plan.Dimensions = new System.Collections.Generic.List<DimensionRow>();
            if (plan.Sections == null) plan.Sections = new System.Collections.Generic.List<SectionRequest>();
            if (plan.Warnings == null) plan.Warnings = new System.Collections.Generic.List<string>();
            if (plan.HoleMarks == null) plan.HoleMarks = new System.Collections.Generic.List<HoleMark>();
            if (plan.Views == null) plan.Views = new System.Collections.Generic.List<ViewPlan>();
            if (plan.MainPartPositions == null) plan.MainPartPositions = new System.Collections.Generic.List<string>();
        }

        private static string Read(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path is required.", "path");
            return File.ReadAllText(path);
        }

        private static void Write(string path, string contents)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path is required.", "path");

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(path, contents);
        }
    }
}
