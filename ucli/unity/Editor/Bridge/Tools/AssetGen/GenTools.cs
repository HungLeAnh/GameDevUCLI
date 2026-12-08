using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `gen.*` wire types served without a provider call. Every handler is wrapped by <see cref="Guarded"/>: its
    /// reply (message, error, data) and any exception text pass through <see cref="SecretScrubber"/> with every key read
    /// this session, so no key can leave the bridge through a `gen` reply.
    /// </summary>
    internal static class GenTools
    {
        public static readonly string[] Families = { GenProviders.Image, GenProviders.Audio, GenProviders.Model, GenOps.ImportFamily };

        public static void Register(BridgeToolTable table) => Register(table, GenOps.ForEditor, () => KeyStore.Current.SecretsSeen);

        internal static void Register(BridgeToolTable table, Func<GenOps> ops, Func<IEnumerable<string>> secrets)
        {
            foreach (var family in Families)
            {
                var name = family;
                table.Register($"gen.{name}-providers", Guarded(_ => ops().Providers(name), secrets));
                table.RegisterPending(GenOps.StatusType(name), Guarded(p => ops().Status(name, p), secrets), "job_id");
                table.Register($"gen.{name}-cancel", Guarded(p => ops().Cancel(p), secrets), "job_id");
            }
            table.Register("gen.image-remove-background", Guarded(p => ops().RemoveBackground(p), secrets), "imagePath");
            table.Register("gen.import-file", Guarded(p => ops().ImportFile(p), secrets),
                "sourcePath", "name", "outputFolder", "targetSize", "animationType");
        }

        /// <summary>The handler with its reply scrubbed and its exceptions turned into scrubbed tool errors.</summary>
        internal static BridgeToolTable.Handler Guarded(Func<JObject, UcliToolResult> handler, Func<IEnumerable<string>> secrets)
        {
            return parameters =>
            {
                UcliToolResult result;
                try
                {
                    result = handler(parameters);
                }
                catch (Exception exception)
                {
                    return SecretScrubber.FromException(exception, SafeSecrets(secrets));
                }
                return SecretScrubber.Scrub(result ?? UcliToolResult.Fail("gen returned no result"), SafeSecrets(secrets));
            };
        }

        private static IEnumerable<string> SafeSecrets(Func<IEnumerable<string>> secrets)
        {
            try
            {
                return secrets?.Invoke() ?? new string[0];
            }
            catch (Exception)
            {
                return new string[0];
            }
        }
    }
}
