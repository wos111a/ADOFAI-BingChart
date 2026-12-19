// 仅在无 Unity 的测试进程中使用。让集成层实际执行反射取值、挂载、停止、恢复和丢弃后台结果。
using System;
using UnityEngine;
public class scnGame : Component
{
    public string levelPath;
    public ChartData levelData;
}
public class ChartData { public string song, songFilename; }
public class scnEditor : Component
{
    public static scnEditor instance = new scnEditor();
    public bool isLoading, showingPopup;
    public scnGame customLevel = new scnGame();
    public ChartData levelData => customLevel.levelData;
    public bool playMode { get; set; }
    public bool pausedInPlayMode { get; set; }
}
public class scrConductor
{
    public static scrConductor instance = new scrConductor();
    public AudioSource song = new AudioSource { clip = new AudioClip(), volume = .8f, time=.1f, isPlaying=true };
    public double songposition_minusi => song.time;
}
namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public string name;
        public int handle;
        public GameObject[] GetRootGameObjects() => Array.Empty<GameObject>();
    }
    public class SceneManager { public static Scene GetActiveScene() => new Scene { name="scnEditor", handle=1 }; }
}
namespace UnityEngine
{
    public class Object
    {
        public bool destroyed;
        public string name;
        public static void Destroy(Object obj) { if (obj != null) obj.destroyed=true; }
        public static void DontDestroyOnLoad(Object obj) {}
    }
    public class Component : Object { public GameObject gameObject; }
    public class MonoBehaviour : Component {}
    public class Transform : Component { public int childCount => 0; public Transform GetChild(int i)=>null; }
    public class GameObject : Object
    {
        public Transform transform = new Transform();
        public GameObject(string n) { name=n; }
        public bool activeSelf;
        public void SetActive(bool v) { activeSelf=v; }
        public T AddComponent<T>() where T:Component,new() => new T {gameObject=this};
        public T[] GetComponents<T>() => Array.Empty<T>();
    }
    public class AudioClip : Object
    {
        public float length;
        public static AudioClip Create(string n,int size,int channels,int sr,bool stream) =>
            new AudioClip {name=n, length=(float)size/sr};
        public bool SetData(float[] samples,int start) => samples.Length>0;
    }
    public class AudioSource : Component
    {
        public AudioClip clip;
        public bool isPlaying, playOnAwake, loop, ignoreListenerPause;
        public float time, volume, spatialBlend;
        public void Play() { isPlaying=true; }
        public void Stop() { isPlaying=false; time=0; }
        public void Pause() { isPlaying=false; }
    }
    public static class Time { public static float unscaledTime; }
    public static class Application { public static void OpenURL(string url) {} }
    public static class GUIUtility { public static string systemCopyBuffer; }
    public static class Mathf
    {
        public static float Abs(float f)=>Math.Abs(f);
        public static float Clamp01(float f)=>Math.Clamp(f,0,1);
        public static float Clamp(float f,float a,float b)=>Math.Clamp(f,a,b);
        public static int Clamp(int f,int a,int b)=>Math.Clamp(f,a,b);
    }
    public enum KeyCode { None, Escape, Tab, LeftControl, RightControl, LeftShift, RightShift, LeftAlt, RightAlt, LeftCommand, RightCommand, Mouse0, Mouse6 }
    public class Input
    {
        public static bool Shortcut;
        public static bool GetKeyDown(KeyCode k)=>Shortcut && k==KeyCode.Tab;
        public static bool GetKey(KeyCode k)=>Shortcut && k==KeyCode.LeftControl;
    }
}
namespace UnityModManagerNet
{
    public class UnityModManager
    {
        public class Logger { public void Log(string s) {} public void Error(string s) => throw new Exception(s); }
        public class ModEntry { public string Path; public Logger Logger=new Logger(); public Action<ModEntry> OnGUI, OnSaveGUI; }
    }
}
namespace BingChart
{
    static class Overlay
    {
        public static void Draw(){}
        public static void Toast(string msg,float duration=0){}
        public static void Launcher(){}
        public static void CaptureCanceled(){}
    }
}
