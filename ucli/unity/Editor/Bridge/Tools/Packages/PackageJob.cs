using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// An add, remove or embed the Package Manager is working on (or finished). It is stored, and shown by `status`, as one
    /// JSON record with snake_case keys.
    /// </summary>
    internal sealed class PackageJob
    {
        public const string Running = "running";
        public const string Succeeded = "succeeded";
        public const string Failed = "failed";

        public string JobId { get; }
        public string Operation { get; }

        /// <summary>The name, name@version, git URL or path the job was asked for.</summary>
        public string Package { get; }

        public long StartedUnixMs { get; }
        public string Status { get; private set; } = Running;
        public long LastUpdateUnixMs { get; set; }
        public long? FinishedUnixMs { get; private set; }
        public string Error { get; private set; }
        public string ResultName { get; private set; }
        public string ResultVersion { get; private set; }

        public PackageJob(string jobId, string operation, string package, long startedUnixMs)
        {
            JobId = jobId;
            Operation = operation;
            Package = package;
            StartedUnixMs = startedUnixMs;
            LastUpdateUnixMs = startedUnixMs;
        }

        /// <summary>Ends the job: succeeded when there is no error, else failed with it.</summary>
        public void Settle(string error, string resultName, string resultVersion, long nowMs)
        {
            Status = error == null ? Succeeded : Failed;
            Error = error;
            ResultName = resultName;
            ResultVersion = resultVersion;
            FinishedUnixMs = nowMs;
            LastUpdateUnixMs = nowMs;
        }

        public JObject ToRecord()
        {
            var record = new JObject();
            record.Add("job_id", JobId);
            record.Add("status", Status);
            record.Add("operation", Operation);
            record.Add("package_", Package);
            record.Add("started_unix_ms", StartedUnixMs);
            record.Add("finished_unix_ms", FinishedUnixMs.HasValue ? new JValue(FinishedUnixMs.Value) : JValue.CreateNull());
            record.Add("last_update_unix_ms", LastUpdateUnixMs);
            record.Add("error", OrNull(Error));
            record.Add("result_version", OrNull(ResultVersion));
            record.Add("result_name", OrNull(ResultName));
            return record;
        }

        /// <summary>A stored record back as a job; null when it has no id.</summary>
        public static PackageJob FromRecord(JToken record)
        {
            var id = (string)record["job_id"];
            if (string.IsNullOrWhiteSpace(id)) return null;
            return new PackageJob(id, (string)record["operation"], (string)record["package_"], (long?)record["started_unix_ms"] ?? 0)
            {
                Status = (string)record["status"] ?? Running,
                LastUpdateUnixMs = (long?)record["last_update_unix_ms"] ?? 0,
                FinishedUnixMs = (long?)record["finished_unix_ms"],
                Error = (string)record["error"],
                ResultName = (string)record["result_name"],
                ResultVersion = (string)record["result_version"],
            };
        }

        private static JToken OrNull(string text) => text == null ? JValue.CreateNull() : new JValue(text);
    }
}
