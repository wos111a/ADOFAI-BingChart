using System;
using System.Collections.Generic;
using UnityEngine;

namespace BingChart.UI
{
    internal sealed class UnityCanvas : Canvas
    {
        readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
        readonly GUIContent content = new GUIContent();
        public float Zoom=1;
        public float Left, Top;
        public bool Paint;
        float clipX,clipY;
        Font face;
        bool triedFont;
        public static Color Tint(int rgb)
        {
            return new Color(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,1);
        }
        Rect RectOf(float x,float y,float w,float h)
        {
            return new Rect(Left+(x-clipX)*Zoom,Top+(y-clipY)*Zoom,w*Zoom,h*Zoom);
        }
        public override void Clip(float x,float y,float w,float h)
        {
            if (!Paint) return;
            GUI.BeginGroup(RectOf(x,y,w,h));
            clipX=x+Left/Zoom; clipY=y+Top/Zoom;
        }
        public override void EndClip()
        {
            if(!Paint) return;
            GUI.EndGroup();
            clipX=clipY=0;
        }
        public override void Ice(float x,float y,float size)
        {
            if(Paint) GUI.DrawTexture(RectOf(x,y,size,size),Icons.Cube);
        }
        public override void Box(float x,float y,float w,float h,int rgb,float radius=0)
        {
            if(Paint && w>0 && h>0)
                GUI.DrawTexture(RectOf(x,y,w,h),Icons.White,ScaleMode.StretchToFill,true,0,Tint(rgb),0,radius*Zoom);
        }
        public override void Line(float x,float y,float x2,float y2,int rgb,float width=2)
        {
            if(!Paint) return;
            var from=RectOf(x,y,0,0).position;
            var d=RectOf(x2,y2,0,0).position-from;
            var old=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,from);
            Box(x-width/2,y-width/2,d.magnitude/Zoom+width,width,rgb,width/2);
            GUI.matrix=old;
        }
        GUIStyle Style(int size,Align align,bool bold)
        {
            int id=size*8+(int)align*2+(bold?1:0);
            if(styles.TryGetValue(id,out GUIStyle cached)) return cached;
            if(!triedFont)
            {
                triedFont=true;
                try { face=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Malgun Gothic","Segoe UI","Arial"},18); }
                catch { face=null; }
            }
            var style=new GUIStyle(GUI.skin.label)
            {
                fontSize=size, fontStyle=bold?FontStyle.Bold:FontStyle.Normal,
                wordWrap=false, richText=false, clipping=TextClipping.Clip,
                padding=new RectOffset(), margin=new RectOffset(),
                alignment=align==Align.Right?TextAnchor.MiddleRight:align==Align.Center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft
            };
            if(face!=null) style.font=face;
            styles[id]=style;
            return style;
        }
        public override void Text(float x,float y,float w,float h,string text,int size,int color,Align align=Align.Left,bool bold=false)
        {
            if(!Paint || string.IsNullOrEmpty(text) || w<=0) return;
            var r=RectOf(x,y,w,h);
            int px=Mathf.RoundToInt(size*Zoom);
            int min=Mathf.RoundToInt(Math.Min(13,size)*Zoom);
            var style=Style(px,align,bold);
            content.text=text;
            while(px>min && style.CalcSize(content).x>r.width) style=Style(--px,align,bold);
            if(style.CalcSize(content).x>r.width)
            {
                int lo=0,hi=text.Length;
                while(hi-lo>1)
                {
                    int mid=(lo+hi)/2;
                    content.text=text.Substring(0,mid)+"…";
                    if(style.CalcSize(content).x<=r.width) lo=mid; else hi=mid;
                }
                content.text=text.Substring(0,lo)+"…";
            }
            style.normal.textColor=Tint(color);
            GUI.Label(r,content,style);
        }
    }
}
