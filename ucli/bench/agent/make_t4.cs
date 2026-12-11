// Builds the T4 scene (Assets/__bench/BenchAudio.unity). Needs Assets/__bench/Audio/beep.wav imported first.
// Written for the Editor's C# 6 evaluator: no local functions, no tuples.
var clip = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AudioClip>("Assets/__bench/Audio/beep.wav");
if (clip == null) return "no clip";
var target = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
System.Func<string, UnityEngine.Transform, UnityEngine.GameObject> Make = (name, parent) => {
    var go = new UnityEngine.GameObject(name);
    if (parent != null) go.transform.SetParent(parent, false);
    else UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, target);
    return go;
};
System.Action<UnityEngine.GameObject, bool> Src = (go, withClip) => {
    var s = go.AddComponent<UnityEngine.AudioSource>();
    s.playOnAwake = false;
    if (withClip) s.clip = clip;
};
var sfx = Make("Sfx", null);
var jump = Make("Sfx_Jump", sfx.transform); Src(jump, true);
var coin = Make("Sfx_Coin", sfx.transform); Src(coin, false);
var hit = Make("Sfx_Hit", sfx.transform); Src(hit, true); hit.SetActive(false);
var die = Make("Sfx_Die", sfx.transform); Src(die, false); die.SetActive(false);
var music = Make("Music", null); Src(music, true);
var ambient = Make("Ambient", null);
var wind = Make("Wind", ambient.transform); Src(wind, false);
var rain = Make("Rain", ambient.transform); Src(rain, true);
var forest = Make("Forest", ambient.transform);
var birds = Make("Birds", forest.transform); Src(birds, false);
var ui = Make("UI", null);
var click = Make("Click", ui.transform); Src(click, false); Src(click, true);   // two sources: one empty, one with a clip
var player = Make("Player", null); player.AddComponent<UnityEngine.Rigidbody>(); Src(player, false);
var light = Make("Light", null); light.AddComponent<UnityEngine.Light>();
var saved = UnityEditor.SceneManagement.EditorSceneManager.SaveScene(target, "Assets/__bench/BenchAudio.unity");
UnityEditor.SceneManagement.EditorSceneManager.CloseScene(target, true);
return "saved=" + saved;
