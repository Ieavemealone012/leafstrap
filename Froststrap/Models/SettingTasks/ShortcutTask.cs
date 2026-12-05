// SPDX-FileCopyrightText: 2026 Froststrap
//
// SPDX-License-Identifier: MPL-2.0

namespace Froststrap.Models.SettingTasks
{
    internal class ShortcutTask : BoolBaseTask
    {
        private readonly string _shortcutPath;

        private readonly string _exeFlags;

        public ShortcutTask(string name, string lnkFolder, string lnkName, string exeFlags = "") : base("Shortcut", name)
        {
            _shortcutPath = Path.Combine(lnkFolder, lnkName);
            _exeFlags = exeFlags;

            OriginalState = File.Exists(Shortcut.ResolvePath(_shortcutPath));
        }

        public static ShortcutTask ForSettings(string name, string folder, string file, string arguments = "")
        {
            return App.PendingSettingTasks.TryGetValue($"Shortcut.{name}", out var pending) && pending is ShortcutTask task
                ? task : new ShortcutTask(name, folder, file, arguments);
        }

        public override void Execute()
        {
            if (NewState)
            {
                if (!Shortcut.Create(Paths.Process, _exeFlags, _shortcutPath))
                    return;
            }
            else
                Shortcut.Delete(_shortcutPath);

            OriginalState = NewState;
        }
    }
}
