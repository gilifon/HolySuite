using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

namespace HolyLogger.Tests
{
    // A REAL DataAccess ON A THROWAWAY DATABASE FILE.
    //
    // DataAccess can normally only be had through GetInstance(), and that opens the operator's own
    // logDB.db. No test may ever do that. So the object is made here WITHOUT running its
    // constructor, pointed at a new empty file in the temporary folder, and then its own private
    // "open" and "create the tables" steps are run on that file. Everything after that - Insert,
    // Delete, RunInTransaction - is the program's real code, working on a file nobody cares about.
    //
    // NEVER call DataAccess.GetInstance() from a test.
    public static class TestDb
    {
        static readonly string Folder =
            Path.Combine(Path.GetTempPath(), "HolyLoggerTests-" + Guid.NewGuid().ToString("N"));

        static readonly List<IDisposable> Open = new List<IDisposable>();

        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

        public static void SendTheProgramsLogToATempFile()
        {
            Directory.CreateDirectory(Folder);
            FieldInfo path = typeof(HolyLogger.Log).GetField("_path", Hidden);
            if (path == null) throw new Exception("Log._path was not found - the tests must not run "
                + "until they can keep HolyLogger's log file away from the operator's own.");
            path.SetValue(null, Path.Combine(Folder, "holylogger-tests.log"));
        }

        // A new, empty database with every table the program makes for a new operator.
        public static DataAccess New()
        {
            Directory.CreateDirectory(Folder);
            return OpenCopy(Path.Combine(Folder, "test-" + Guid.NewGuid().ToString("N") + ".db"));
        }

        // The same on a file that is there already: a COPY of a database, never the operator's own.
        public static DataAccess OpenCopy(string file)
        {
            if (file.IndexOf("4Z1KD", StringComparison.OrdinalIgnoreCase) >= 0) throw new Exception("not a copy: " + file);

            Type t = typeof(DataAccess);
            var dal = (DataAccess)FormatterServices.GetUninitializedObject(t);

            // The constructor did not run, so the two things it would have set are set here.
            Set(t, dal, "_dbLock", new object());
            Set(t, dal, "dbPath", file);

            Call(t, dal, "OpenWithRetry");
            Call(t, dal, "UpdateSchema");

            object con = t.GetField("con", Hidden).GetValue(dal);
            if (con is IDisposable d) Open.Add(d);
            return dal;
        }

        // The file a test database lives in, so a test can prove it is not the operator's.
        public static string FileOf(DataAccess dal)
        {
            return (string)typeof(DataAccess).GetField("dbPath", Hidden).GetValue(dal);
        }

        // One value straight from the test database, for checking what the program left behind.
        public static long Scalar(DataAccess dal, string sql)
        {
            var con = (System.Data.SQLite.SQLiteConnection)typeof(DataAccess).GetField("con", Hidden).GetValue(dal);
            using (var cmd = new System.Data.SQLite.SQLiteCommand(sql, con))
                return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public static void DeleteTempFiles()
        {
            foreach (IDisposable d in Open) { try { d.Dispose(); } catch { } }
            Open.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { Directory.Delete(Folder, true); } catch { }
        }

        static void Set(Type t, object target, string field, object value)
        {
            FieldInfo f = t.GetField(field, Hidden);
            if (f == null) throw new Exception("DataAccess." + field + " was not found.");
            f.SetValue(target, value);
        }

        static void Call(Type t, object target, string method)
        {
            MethodInfo m = t.GetMethod(method, Hidden, null, Type.EmptyTypes, null);
            if (m == null) throw new Exception("DataAccess." + method + "() was not found.");
            try { m.Invoke(target, null); }
            catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
        }
    }
}
