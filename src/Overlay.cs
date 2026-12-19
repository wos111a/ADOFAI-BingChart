using System;
using BingChart.UI;
using UnityEngine;

namespace BingChart
{
    // Unity 入口只做坐标换算、事件转发和轻量的游戏内通知。
    public static class Overlay
    {
        static readonly Studio panel = new Studio();
        static readonly UnityCanvas draw = new UnityCanvas();
        static string toastMsg = "";
        static float toastUntil;
        static bool savePending;
        static int ignoreEscapeFrame = -1;

        public static void Toast(string msg,float sec=3.2f)
        {
            toastMsg=msg;
            toastUntil=Time.unscaledTime+sec;
        }

        internal static void Launcher()
        {
            var area=GUILayoutUtility.GetRect(1f,116f,GUILayout.ExpandWidth(true));
            float width=Mathf.Min(680,area.width);
            draw.Zoom=1; draw.Left=area.x; draw.Top=area.y;
            draw.Paint=Event.current.type==EventType.Repaint;
            draw.Box(0,4,width,104,0x102338,14);
            draw.Ice(16,25,54);
            draw.Text(83,17,width-235,38,Loc.T("冰谱")+"   /   v"+ModMain.Version,19,0xFFFFFF,Align.Left,true);
            draw.Text(83,56,width-234,31,ModMain.CurrentSongKey.Length==0?ModMain.HotkeyText():ModMain.CurrentSongTitle,15,0xAAC1D6);
            var button=new Rect(area.x+width-145,area.y+33,128,44);
            bool over=button.Contains(Event.current.mousePosition);
            draw.Box(width-145,33,128,44,over?0xA2FFEB:0x63F2DB,10);
            draw.Text(width-145,33,128,44,Loc.T("设置"),17,0x102338,Align.Center,true);
            if(!ModMain.UiSettingsOpen && over && Event.current.type==EventType.MouseDown && Event.current.button==0)
            {
                ModMain.UiSettingsOpen=true;
                Event.current.Use();
            }
        }

        static void Close()
        {
            panel.Close();
            ModMain.CaptureMode=0;
            ModMain.UiSettingsOpen=false;
            ModMain.StopAllPreviews();
            ModMain.SaveConfig();
            savePending=false;
        }

        public static void Draw()
        {
            bool open=ModMain.UiSettingsOpen;
            if(!open && ModMain.CardMode==0 && Time.unscaledTime>=toastUntil) return;
            var e=Event.current;
            if(e.type==EventType.Layout || e.type==EventType.Used) return;
            var old=GUI.color;
            int oldDepth=GUI.depth;
            GUI.color=Color.white;
            GUI.depth=-30000;
            try
            {
                draw.Paint=e.type==EventType.Repaint;
                draw.Zoom=Mathf.Min(Mathf.Clamp(Mathf.Min(Screen.width/1130f,Screen.height/764f),1f,2.6f),
                    Mathf.Min(Screen.width/604f,Screen.height/405f));
                if(draw.Zoom<=0) return;
                float sw=Screen.width/draw.Zoom, sh=Screen.height/draw.Zoom;
                draw.Left=draw.Top=0;
                if(!open)
                {
                    if(ModMain.CardMode!=0) Card(sw);
                    else if(Time.unscaledTime<toastUntil) ToastBox(14,14,Mathf.Min(sw-28,404));
                    return;
                }
                float width=Mathf.Min(sw-24,1060), height=Mathf.Min(sh-24,700);
                float left=(sw-width)/2,top=(sh-height)/2;
                if(draw.Paint)
                {
                    GUI.color=new Color(.023f,.057f,.103f,.86f);
                    GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Icons.White);
                    GUI.color=Color.white;
                    if(ModMain.cfg.Snow) Snow(sw,sh);
                    draw.Box(left-2,top+5,width+4,height,0x071624,20);
                }
                draw.Left=left*draw.Zoom; draw.Top=top*draw.Zoom;
                var pointer=new Pointer { Type=Gesture.Paint, X=e.mousePosition.x/draw.Zoom-left,
                    Y=e.mousePosition.y/draw.Zoom-top };
                if(e.type==EventType.ScrollWheel)
                {
                    pointer.Type=Gesture.Wheel; pointer.Wheel=e.delta.y;
                }
                else if(e.type==EventType.MouseDown && e.button==0) pointer.Type=Gesture.Down;
                else if(e.type==EventType.MouseDrag) pointer.Type=Gesture.Drag;
                else if(e.rawType==EventType.MouseUp || e.type==EventType.MouseLeaveWindow) pointer.Type=Gesture.Up;
                else if(e.type==EventType.KeyDown && e.keyCode==KeyCode.Escape)
                {
                    if(ModMain.CaptureMode!=0 || Time.frameCount==ignoreEscapeFrame)
                    {
                        ModMain.CaptureMode=0; e.Use(); return;
                    }
                    pointer.Type=Gesture.Cancel;
                }
                else if(!draw.Paint)
                {
                    if(e.isMouse || e.isKey) e.Use();
                    return;
                }
                string action=panel.Draw(draw,ModMain.cfg,ModMain.ReadStatus(),pointer,width,height);
                if(action=="关闭设置") Close();
                else if(action!=null) ModMain.UiAction=action;
                savePending|=panel.Edited;
                if(savePending && !panel.Moving) { ModMain.SaveConfig(); savePending=false; }
                if(Time.unscaledTime<toastUntil && panel.Confirmation==null)
                    ToastBox((width-354)/2,height-64,354);
                if(!draw.Paint && (e.isMouse || e.isKey || e.type==EventType.ScrollWheel)) e.Use();
            }
            finally { GUI.depth=oldDepth; GUI.color=old; }
        }

        internal static void CaptureCanceled() { ignoreEscapeFrame=Time.frameCount; }

        static void Snow(float width,float height)
        {
            for(int i=1;i<78;i++)
            {
                float size=1.1f+i%4*.65f;
                float x=(i*.618034f%1)*width+Mathf.Sin(Time.unscaledTime*.32f+i)*9;
                float y=(i*87+Time.unscaledTime*(5+i%13))%height;
                draw.Box(x,y,size,size,i%4==0?0x85A8BC:0x537389,size/2);
            }
        }
        static void ToastBox(float x,float y,float w)
        {
            draw.Box(x,y,w,46,0x102338,12);
            draw.Box(x+16,y+19,8,8,0x63F2DB,4);
            draw.Text(x+36,y,w-50,46,Loc.T(toastMsg),16,0xFFFFFF);
        }
        static void Card(float sw)
        {
            float w=Mathf.Min(412,sw-28);
            bool error=ModMain.CardMode==3;
            draw.Box(14,14,w,102,0x102338,14);
            draw.Ice(30,28,33);
            draw.Text(74,26,w-150,35,Loc.T(error?"冰谱 出错了":"正在转换冰谱…"),18,error?0xFFACA8:0xFFFFFF,Align.Left,true);
            draw.Text(32,62,w-36,29,Loc.T(error?ModMain.LastError:ModMain.ConvertStep),15,0xC5DCEF);
            if(error)
            {
                draw.Text(w-80,26,78,35,Loc.T("知道了"),15,0x63F2DB,Align.Center,true);
                var e=Event.current;
                if(e.type==EventType.MouseDown && e.button==0 &&
                    new Rect(w-80,26,78,35).Contains(e.mousePosition/draw.Zoom))
                { ModMain.DismissError(); e.Use(); }
            }
            else
            {
                float t=Mathf.Clamp01(ModMain.ConvertProgress01);
                draw.Text(w-80,26,73,35,(t*100).ToString("0")+"%",15,0x63F2DB,Align.Right,true);
                draw.Box(32,97,w-36,5,0x2D475B,3);
                draw.Box(32,97,(w-36)*t,5,0x63F2DB,3);
            }
        }
    }
}
