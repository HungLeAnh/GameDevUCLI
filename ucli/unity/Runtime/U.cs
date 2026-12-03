using System;
using Ucli;
using UnityEngine;

/// <summary>
/// Helpers for `ucli exec` code, in the global namespace so snippets need no `using`. Pure delegation to UcliPath / UcliDump.
/// A System.Type passed as `obj` means static access: U.Get(U.T("Screen"), "width").
/// </summary>
public static class U
{
    public static TObject Find<TObject>() where TObject : UnityEngine.Object
        => UnityEngine.Object.FindObjectOfType<TObject>(true);

    public static TObject[] FindAll<TObject>() where TObject : UnityEngine.Object
        => UnityEngine.Object.FindObjectsOfType<TObject>(true);

    public static GameObject Go(string path) => UcliPath.FindGameObject(path);

    public static Type T(string name) => UcliPath.ResolveType(name);

    public static object Get(object obj, string path) => UcliPath.ResolveFrom(obj, path);

    public static void Set(object obj, string path, object value) => UcliPath.AssignOn(obj, path, value);

    public static string Dump(object obj, int depth = 2) => UcliDump.Dump(obj, depth, 20);

    public static object Call(object obj, string method, params object[] args) => UcliPath.CallOn(obj, method, args);
}
