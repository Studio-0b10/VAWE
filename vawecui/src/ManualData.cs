using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>The in-game manual: made from VAWE's README at build time (tools/make-manual.ps1), so both say the same.</summary>
    public class ManualData
    {
        public class Command { public string group, syntax, text, example; }
        public class Guide { public string title, text; }
        public class Setting { public string name, @default, text; }

        public List<Command> commands = new List<Command>();
        public List<Guide> guides = new List<Guide>();
        public List<Setting> settings = new List<Setting>();

        public static ManualData Load(ICoreClientAPI capi)
        {
            try
            {
                using var s = typeof(ManualData).Assembly.GetManifestResourceStream("vawe-manual.json");
                if (s == null) return new ManualData();
                using var r = new StreamReader(s);
                return JsonConvert.DeserializeObject<ManualData>(r.ReadToEnd()) ?? new ManualData();
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] manual unreadable: " + e.Message); return new ManualData(); }
        }
    }
}
