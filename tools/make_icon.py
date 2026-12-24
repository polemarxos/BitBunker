"""Draws the icon options; `make_icon.py a` also writes BitBunker/app.ico from option a."""
import io, sys, cairosvg
from PIL import Image, ImageDraw, ImageFont
DEFS='''<defs>
<linearGradient id="n" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3f6fd1"/><stop offset="1" stop-color="#1d3f91"/></linearGradient>
<linearGradient id="nd" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#2a53ad"/><stop offset="1" stop-color="#16306f"/></linearGradient>
<linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ffd978"/><stop offset="1" stop-color="#e09a1c"/></linearGradient>
<linearGradient id="s" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f4f7fc"/><stop offset="1" stop-color="#c3cde0"/></linearGradient></defs>'''
def lock(x,y,s,body='url(#g)',bow='#c3cde0',hole='#16306f'):
    return f'''<g transform="translate({x},{y}) scale({s})"><path d="M22 46V30a28 28 0 0 1 56 0v16" fill="none" stroke="{bow}" stroke-width="13"/>
<rect x="6" y="44" width="88" height="70" rx="13" fill="{body}"/><circle cx="50" cy="73" r="11" fill="{hole}"/><path d="M45 78h10l4 21H41z" fill="{hole}"/></g>'''
GR='<linearGradient id="k" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8e9bb3"/><stop offset="1" stop-color="#566179"/></linearGradient><linearGradient id="d" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#2b364c"/><stop offset="1" stop-color="#161d2c"/></linearGradient>'
def key(x,y,s,c='#16306f'): return f'<g transform="translate({x},{y}) scale({s})"><circle r="11" fill="{c}"/><path d="M-5 4h10l5 24h-20z" fill="{c}"/></g>'
def bits(c):
    out=''
    for r,row in enumerate(['1011','0110','1101']):
        for i,ch in enumerate(row):
            if ch=='1': out+=f'<rect x="{80+i*26}" y="{124+r*26}" width="18" height="18" rx="4" fill="{c}"/>'
    return out
import math
BOLTS=''.join(f'<circle cx="{128+87*math.cos(math.radians(a))}" cy="{128+87*math.sin(math.radians(a))}" r="7.5" fill="#ffd978"/>' for a in range(0,360,45))
SPOKES=''.join(f'<path d="M128 128L{128+57*math.cos(math.radians(a))} {128+57*math.sin(math.radians(a))}" stroke="url(#gs)" stroke-width="14" stroke-linecap="round"/>' for a in (30,90,150,210,270,330)).replace('url(#gs)','#f0b33c')
OPT={
'a':f'''<path d="M16 208C16 112 62 52 128 52s112 60 112 156z" fill="url(#n)"/><path d="M36 208c0-84 38-136 92-136s92 52 92 136z" fill="url(#nd)"/>
<path d="M74 208v-54a54 54 0 0 1 108 0v54z" fill="url(#g)"/>{key(128,152,1.45)}<rect x="8" y="202" width="240" height="20" rx="8" fill="#16306f"/>''',
'b':f'''<circle cx="128" cy="128" r="112" fill="url(#n)"/><circle cx="128" cy="128" r="100" fill="url(#nd)"/>{BOLTS}<circle cx="128" cy="128" r="66" fill="url(#n)"/>
{SPOKES}<circle cx="128" cy="128" r="43" fill="none" stroke="#f0b33c" stroke-width="11"/><circle cx="128" cy="128" r="20" fill="url(#g)"/>''',
'c':f'''<path d="M16 208C16 112 62 48 128 48s112 64 112 160z" fill="url(#n)"/><path d="M62 208v-78a22 22 0 0 1 22-22h88a22 22 0 0 1 22 22v78z" fill="#101f4a"/>{bits('#ffc850')}<rect x="8" y="202" width="240" height="20" rx="8" fill="#16306f"/>''',
'd':f'''<path d="M20 66a16 16 0 0 1 16-16h56l22 24h104a16 16 0 0 1 16 16v110a16 16 0 0 1-16 16H36a16 16 0 0 1-16-16z" fill="url(#nd)"/><path d="M20 98h214v102a16 16 0 0 1-16 16H36a16 16 0 0 1-16-16z" fill="url(#n)"/>
<path d="M66 216v-42a62 62 0 0 1 124 0v42z" fill="url(#g)"/>{key(128,166,1.3)}''',
}
def png(k,size): return Image.open(io.BytesIO(cairosvg.svg2png(bytestring=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">{DEFS}<defs>{GR}</defs>{OPT[k]}</svg>'.encode(),output_width=size,output_height=size))).convert('RGBA')
if __name__=='__main__':
    if len(sys.argv)>1:
        k=sys.argv[1]; sizes=[16,20,24,32,40,48,64,128,256]
        ims=[png(k,s) for s in sizes]; ims[-1].save('BitBunker/app.ico',sizes=[(s,s) for s in sizes],append_images=ims[:-1]); ims[-1].save('docs/icon.png')
    f=lambda s:ImageFont.truetype('/usr/share/fonts/truetype/open-sans/OpenSans-Semibold.ttf',s)
    sheet=Image.new('RGB',(1200,560),'#f6f8fa'); d=ImageDraw.Draw(sheet); d.rectangle((0,360,1200,560),fill='#14171d')
    for i,(k,t) in enumerate(zip('abcd',['1  Καταφύγιο','2  Θωρακισμένη πόρτα','3  Καταφύγιο με bits','4  Φάκελος-καταφύγιο'])):
        x=i*300; im=png(k,190); sheet.paste(im,(x+55,40),im); d.text((x+150,275),t,font=f(22),fill='#18202a',anchor='mm')
        px=x+28
        for y,c in ((312,0),(420,1)):
            px=x+40
            for s in (16,24,32,48,64) if c else (16,24,32):
                im=png(k,s); sheet.paste(im,(px,y+(32-s if s<=32 else 0)//2),im); px+=s+16
    sheet.save('docs/icon-options.png')
