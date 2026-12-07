using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;

namespace Ucli.Editor
{
    public struct ConsoleEntry
    {
        public int Index;
        public string Type;      // error | warning | log
        public string Message;   // first line only
        public string File;
        public int Line;
        public string Kind;      // Error | Warning | Log | Exception | Assert
        public string FullMessage; // the whole message, stack trace included
    }

    /// <summary>Reads the Editor console through the internal UnityEditor.LogEntries API (reflection).</summary>
    public static class UcliLogEntries
    {
        public const string ErrorType = "error";
        public const string WarningType = "warning";
        public const string LogType = "log";

        private const int ErrorModeMask = (1 << 0) | (1 << 1) | (1 << 4) | (1 << 6) | (1 << 8) | (1 << 11)
                                          | (1 << 13) | (1 << 17) | (1 << 21) | (1 << 22);
        private const int WarningModeMask = (1 << 7) | (1 << 9) | (1 << 12);
        private const int ExceptionModeMask = 1 << 17;
        private const int AssertModeMask = (1 << 1) | (1 << 21);
        private const string ExceptionKind = "Exception";
        private const string AssertKind = "Assert";
        // ConsoleWindow.ConsoleFlags: the window's Collapse toggle and its Log/Warning/Error filters change what LogEntries
        // returns, so reads pin the view to "every entry, uncollapsed" and put the user's setting back afterwards.
        private const int CollapseFlag = 1 << 0;
        private const int ShowAllLevelsFlags = (1 << 7) | (1 << 8) | (1 << 9);
        private const BindingFlags AnyMember = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Assembly EditorAssembly = typeof(EditorApplication).Assembly;
        private static readonly Type EntriesType = EditorAssembly.GetType("UnityEditor.LogEntries");
        private static readonly Type EntryType = EditorAssembly.GetType("UnityEditor.LogEntry");
        private static readonly MethodInfo StartGetting = EntriesType?.GetMethod("StartGettingEntries", AnyMember);
        private static readonly MethodInfo EndGetting = EntriesType?.GetMethod("EndGettingEntries", AnyMember);
        private static readonly MethodInfo GetEntry = EntriesType?.GetMethod("GetEntryInternal", AnyMember);
        private static readonly MethodInfo ClearEntries = EntriesType?.GetMethod("Clear", AnyMember);
        private static readonly FieldInfo ModeField = EntryType?.GetField("mode", AnyMember);
        private static readonly FieldInfo MessageField = EntryType?.GetField("message", AnyMember);
        private static readonly FieldInfo FileField = EntryType?.GetField("file", AnyMember);
        private static readonly PropertyInfo ConsoleFlagsProperty = EntriesType?.GetProperty("consoleFlags", AnyMember);
        private static readonly FieldInfo LineField = EntryType?.GetField("line", AnyMember);

        public static bool IsAvailable => StartGetting != null && EndGetting != null && GetEntry != null
                                          && ModeField != null && MessageField != null && FileField != null && LineField != null;

        /// <summary>Empties the Editor console, as the window's Clear button does.</summary>
        public static void Clear()
        {
            if (ClearEntries == null) throw new InvalidOperationException("UnityEditor.LogEntries.Clear is not reflectable in this Unity version");
            ClearEntries.Invoke(null, null);
        }

        public static int Count()
        {
            RequireAvailable();
            return WithFullView(() =>
            {
                var count = (int)StartGetting.Invoke(null, null);
                EndGetting.Invoke(null, null);
                return count;
            });
        }

        /// <summary>Entries with index >= from, oldest first, that satisfy the filter.</summary>
        public static List<ConsoleEntry> Read(int from, Func<ConsoleEntry, bool> accept)
        {
            RequireAvailable();
            return WithFullView(() => ReadStarted(from, accept));
        }

        private static List<ConsoleEntry> ReadStarted(int from, Func<ConsoleEntry, bool> accept)
        {
            var entries = new List<ConsoleEntry>();
            var count = (int)StartGetting.Invoke(null, null);
            try
            {
                var raw = Activator.CreateInstance(EntryType);
                for (var i = Math.Max(0, from); i < count; i++)
                {
                    GetEntry.Invoke(null, new[] { i, raw });
                    var entry = Convert(i, raw);
                    if (accept(entry)) entries.Add(entry);
                }
            }
            finally { EndGetting.Invoke(null, null); }
            return entries;
        }

        private static T WithFullView<T>(Func<T> read)
        {
            if (ConsoleFlagsProperty == null) return read();
            var original = (int)ConsoleFlagsProperty.GetValue(null);
            ConsoleFlagsProperty.SetValue(null, (original | ShowAllLevelsFlags) & ~CollapseFlag);
            try { return read(); }
            finally { ConsoleFlagsProperty.SetValue(null, original); }
        }

        private static ConsoleEntry Convert(int index, object raw)
        {
            var message = (string)MessageField.GetValue(raw) ?? "";
            var newline = message.IndexOf('\n');
            var mode = (int)ModeField.GetValue(raw);
            return new ConsoleEntry
            {
                Index = index,
                Type = TypeOfMode(mode),
                Message = newline < 0 ? message : message.Substring(0, newline),
                File = (string)FileField.GetValue(raw) ?? "",
                Line = (int)LineField.GetValue(raw),
                Kind = KindOfMode(mode),
                FullMessage = message,
            };
        }

        private static string KindOfMode(int mode)
        {
            if ((mode & ExceptionModeMask) != 0) return ExceptionKind;
            if ((mode & AssertModeMask) != 0) return AssertKind;
            switch (TypeOfMode(mode))
            {
                case ErrorType: return "Error";
                case WarningType: return "Warning";
                default: return "Log";
            }
        }

        private static string TypeOfMode(int mode)
        {
            if ((mode & ErrorModeMask) != 0) return ErrorType;
            return (mode & WarningModeMask) != 0 ? WarningType : LogType;
        }

        private static void RequireAvailable()
        {
            if (!IsAvailable) throw new InvalidOperationException("UnityEditor.LogEntries is not reflectable in this Unity version");
        }
    }
}
