using System.Collections.Generic;
using System.Linq;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>An <see cref="IPackageRequest"/> over a Unity Package Manager request.</summary>
    internal sealed class UnityPackageRequest : IPackageRequest
    {
        private readonly Request request;

        public UnityPackageRequest(Request request)
        {
            this.request = request;
        }

        public bool IsCompleted => request.IsCompleted;

        public string Error => request.IsCompleted && request.Status == StatusCode.Failure ? request.Error?.message ?? "Unknown package manager error" : null;

        public string ResultName => Installed()?.name;

        public string ResultVersion => Installed()?.version;

        public IReadOnlyList<PackageSummary> Items
        {
            get
            {
                if (!request.IsCompleted || request.Status != StatusCode.Success) return new List<PackageSummary>();
                if (request is ListRequest list) return list.Result.Select(UnityPackageBackend.Summarise).ToList();
                if (request is SearchRequest search) return search.Result.Select(UnityPackageBackend.Summarise).ToList();
                return new List<PackageSummary>();
            }
        }

        private PackageInfo Installed()
        {
            if (!request.IsCompleted || request.Status != StatusCode.Success) return null;
            if (request is AddRequest add) return add.Result;
            if (request is EmbedRequest embed) return embed.Result;
            return null;
        }
    }
}
