// Reference solve for T5, used only to validate the checker.
System.IO.Directory.CreateDirectory("Assets/__bench/Prefabs");
var coin = new UnityEngine.GameObject("Coin");
var circle = coin.AddComponent<UnityEngine.CircleCollider2D>();
circle.isTrigger = true; circle.radius = 0.5f;
coin.AddComponent<UnityEngine.Rigidbody2D>().bodyType = UnityEngine.RigidbodyType2D.Kinematic;
var shadow = new UnityEngine.GameObject("Shadow");
shadow.transform.SetParent(coin.transform, false);
shadow.transform.localPosition = new UnityEngine.Vector3(0, -0.5f, 0);
bool ok;
UnityEditor.PrefabUtility.SaveAsPrefabAsset(coin, "Assets/__bench/Prefabs/Coin.prefab", out ok);
UnityEngine.Object.DestroyImmediate(coin);
return "saved=" + ok;
