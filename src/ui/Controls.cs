using System;

namespace BingChart.UI
{
    internal partial class Studio
    {
        bool Button(float a,float b,float width,float height,string text,int face=Sky,bool enabled=true)
        {
            bool over=enabled && Hover(a,b,width,height);
            int bg=!enabled ? (face==Mint?0x335367:0xEDF1F6) : !over ? face :
                face==Sky?0xD9E7FF:face==Mint?0xA2FFEB:face==Red?0x9B223D:0x1645B9;
            int fg=!enabled?(face==Mint?Fog:Quiet):face==Mint?Navy:face==Sky?Blue:White;
            g.Box(a,b,width,height,bg,9);
            g.Text(a+5,b,width-10,height,T(text),16,fg,Align.Center,true);
            return enabled && Click(a,b,width,height);
        }

        int Segments(float a,float b,float width,float height,string[] options,int index)
        {
            g.Box(a,b,width,height,0xDFE8F1,10);
            float step=(width-6)/options.Length;
            for(int i=0;i<options.Length;i++)
            {
                float left=a+3+i*step;
                if(index==i || Hover(left,b,step,height))
                    g.Box(left,b+3,step,height-6,index==i?White:Paper,8);
                g.Text(left+2,b,step-4,height,T(options[i]),15,i==index?Blue:Muted,Align.Center,i==index);
                if(Click(left,b,step,height)) index=i;
            }
            return index;
        }
        void Switch(float a,float b,ref bool v,bool dark)
        {
            if(Click(a-4,b-9,52,41)) { v=!v; Edited=true; }
            g.Box(a,b,44,24,v?(dark?Mint:Blue):dark?0x49667C:0xB6C5D4,12);
            g.Box(a+(v?23:3),b+3,18,18,v&&dark?Navy:White,9);
        }

        void Card(float height)
        {
            g.Box(x,y+2,w,height,0xDFE8F1,15);
            g.Box(x,y,w,height,White,15);
        }
        void Advance(float height) { y+=height+14; }
        void RuleAt(float top) { g.Box(x+22,y+top,w-44,1,Rule); }
        void Title(string label,float top=9)
        {
            g.Text(x+22,y+top,w-200,39,T(label),18,Ink,Align.Left,true);
        }
        void Hint(string label,float top,int col=Muted)
        {
            g.Text(x+22,y+top,w-44,30,T(label),15,col);
        }
        void Reset(string area,float top=10)
        {
            if(Click(x+w-105,y+top,84,35)) action=area;
            g.Text(x+w-105,y+top,84,35,T("重置"),14,Hover(x+w-105,y+top,84,35)?Blue:Muted,Align.Right);
        }
        void Toggle(string label,float top,ref bool value)
        {
            g.Text(x+22,y+top,w-108,42,T(label),16,Ink);
            Switch(x+w-66,y+top+9,ref value,false);
        }

        // 控件身份用稳定的参数名。按住拖动时即使移到另一行，仍更新最先按下的参数。
        void Slide(string label,float top,ref float value,float lo,float hi,float step,string unit,
                   bool enabled=true,string zero=null,bool percent=false,bool signed=false)
        {
            float b=y+top, middle=b+22;
            float start=x+Math.Min(212,w*.31f);
            float end=x+w-198, len=end-start;
            float old=value, next=old;
            if(enabled)
            {
                if(Click(start-9,b+1,len+18,42)) drag=label;
                if(drag==label && (p.Type==Gesture.Cancel || p.Type==Gesture.Drag))
                    next=lo+Limit((p.X-start)/len,0,1)*(hi-lo);
                if(Click(end+20,b+5,34,34)) next-=step;
                if(Click(x+w-56,b+5,34,34)) next+=step;
                if(next!=old)
                {
                    value=Limit((float)Math.Round(next/step,MidpointRounding.AwayFromZero)*step,lo,hi);
                    if(Math.Abs(value)<.00001f) value=0;
                    Edited=true;
                }
            }
            float t=Limit((value-lo)/(hi-lo),0,1);
            int col=enabled?Blue:0xAFC1D3;
            g.Text(x+22,b,start-x-36,44,T(label),16,enabled?Ink:Quiet);
            g.Box(start,middle-3,len,6,Rule,3);
            float pivot=lo<0?-lo/(hi-lo):0;
            if(lo<0) g.Box(start+pivot*len-1,middle-7,2,14,Quiet);
            g.Box(start+len*Math.Min(t,pivot),middle-3,len*Math.Abs(t-pivot),6,col,3);
            float radius=drag==label || (enabled&&Hover(start-8,b,len+16,44))?11:9;
            g.Box(start+t*len-radius,middle-radius,2*radius,2*radius,col,radius);
            g.Box(start+t*len-4,middle-4,8,8,White,4);
            for(int i=0;i<2;i++)
            {
                float left=i==0?end+20:x+w-56;
                int tint=enabled?Muted:0xBDCAD6;
                g.Box(left,b+5,34,34,enabled && Hover(left,b+5,34,34)?Sky:Paper,8);
                g.Box(left+11,middle-1,12,2,tint);
                if(i==1) g.Box(left+16,middle-6,2,12,tint);
            }
            string readout=zero!=null && value==0 ? T(zero) :
                (signed&&value>0?"+":"") + (percent?value*100:value).ToString(percent?"0":"0.##") + T(unit);
            g.Text(end+55,b,86,44,readout,15,enabled?Ink:Quiet,Align.Center,true);
        }
    }
}
