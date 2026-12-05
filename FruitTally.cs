using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class Portion {
    public string fruit, name;
    public bool estimated;
    public decimal grams, kcalPer100g, kcal;
}
public class Card {
    public string id, created, filename;
    public string nutritionSource = "USDA FoodData Central, SR Legacy";
    public string detectionStatus = "model_pending";
    public FruitEstimate[] fruits;
    public string visionModel;
    public Portion[] portions;
    public decimal totalKcal;
    public override string ToString() { return DateTimeOffset.Parse(created).LocalDateTime.ToString("dd.MM HH:mm") + "   " + filename; }
}

class Archive : IDisposable {
    const string Lib = "winsqlite3";
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] static extern int sqlite3_open16(string path, out IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int size, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int index);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string value,int size,IntPtr copy);
    IntPtr db;
    public readonly string Folder;
    public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    public Archive(string folder) {
        Folder=folder;
        Directory.CreateDirectory(folder);
        Check(sqlite3_open16(Path.Combine(folder,"history.sqlite"),out db));
        Query("CREATE TABLE IF NOT EXISTS cards (id TEXT PRIMARY KEY, card TEXT NOT NULL)");
    }
    void Check(int rc) { if(rc!=0) throw new IOException(Marshal.PtrToStringUni(sqlite3_errmsg16(db))); }
    List<string> Query(string sql, params string[] values) {
        IntPtr stmt;
        Check(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero));
        try {
            for(int i=0;i<values.Length;i++) Check(sqlite3_bind_text16(stmt,i+1,values[i],-1,new IntPtr(-1)));
            var rows=new List<string>();
            int rc;
            while((rc=sqlite3_step(stmt))==100) rows.Add(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0)));
            if(rc!=101) Check(rc);
            return rows;
        } finally { sqlite3_finalize(stmt); }
    }
    public string Photo(Card card) { return Path.Combine(Folder,card.id+Path.GetExtension(card.filename)); }
    public void Save(Card card,byte[] bytes) {
        string path=Photo(card);
        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) f.Write(bytes,0,bytes.Length);
        try { Query("INSERT INTO cards VALUES (?,?)",card.id,Json.Serialize(card)); }
        catch { File.Delete(path); throw; }
    }
    public List<Card> History() { return Query("SELECT card FROM cards ORDER BY rowid DESC").Select(s=>Json.Deserialize<Card>(s)).ToList(); }
    public void Dispose() { sqlite3_close(db); }
}

class GlassSurface : TableLayoutPanel {
    readonly Color tint;
    readonly int radius;
    Bitmap rendered;
    Point backdropOffset;
    Size backdropSize;
    public GlassSurface(Color tint,int radius) {
        this.tint=tint;
        this.radius=radius;
        BackColor=Color.Transparent;
        DoubleBuffered=true;
    }
    internal static GraphicsPath Rounded(Rectangle bounds,int radius) {
        var path=new GraphicsPath();
        int diameter=Math.Min(radius*2,Math.Min(bounds.Width,bounds.Height));
        if(diameter<=0) { path.AddRectangle(bounds); return path; }
        path.AddArc(bounds.Left,bounds.Top,diameter,diameter,180,90);
        path.AddArc(bounds.Right-diameter,bounds.Top,diameter,diameter,270,90);
        path.AddArc(bounds.Right-diameter,bounds.Bottom-diameter,diameter,diameter,0,90);
        path.AddArc(bounds.Left,bounds.Bottom-diameter,diameter,diameter,90,90);
        path.CloseFigure();
        return path;
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        if(Width<5 || Height<5) { base.OnPaintBackground(e); return; }
        var host=FindForm() as FruitTally;
        if(host==null || !IsHandleCreated) { base.OnPaintBackground(e); return; }
        Point offset=host.PointToClient(PointToScreen(Point.Empty));
        Size hostSize=host.ClientSize;
        if(rendered==null || rendered.Size!=ClientSize || offset!=backdropOffset || hostSize!=backdropSize) {
            if(rendered!=null) rendered.Dispose();
            rendered=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            backdropOffset=offset;
            backdropSize=hostSize;
            using(var surfaceGraphics=Graphics.FromImage(rendered)) {
                host.PaintBackdrop(surfaceGraphics,offset);
                surfaceGraphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var shadow=Rounded(new Rectangle(2,3,Width-4,Height-4),radius))
                using(var shadowFill=new SolidBrush(Color.FromArgb(26,43,51,88)))
                    surfaceGraphics.FillPath(shadowFill,shadow);
                using(var surface=Rounded(new Rectangle(0,0,Width-3,Height-5),radius))
                using(var fill=new SolidBrush(tint))
                using(var rim=new Pen(Color.FromArgb(210,255,255,255),1.2f)) {
                    surfaceGraphics.FillPath(fill,surface);
                    surfaceGraphics.DrawPath(rim,surface);
                }
            }
        }
        e.Graphics.DrawImageUnscaled(rendered,0,0);
    }
    protected override void Dispose(bool disposing) {
        if(disposing && rendered!=null) { rendered.Dispose(); rendered=null; }
        base.Dispose(disposing);
    }
}

sealed class FruitCountCard : GlassSurface {
    readonly string fruit;
    readonly Color fruitColor,valueColor;
    readonly Font titleFont=new Font("Segoe UI",10,FontStyle.Bold);
    readonly Font valueFont=new Font("Segoe UI",18,FontStyle.Bold);
    string count="—";
    public FruitCountCard(string fruit,Color fruitColor,Color valueColor)
        : base(Color.FromArgb(163,255,255,255),13) {
        this.fruit=fruit; this.fruitColor=fruitColor; this.valueColor=valueColor;
        Size=new Size(143,57);
        Margin=new Padding(3);
        AccessibleName=fruit+" —";
    }
    public void SetCount(string value) {
        if(count==value) return;
        count=value;
        AccessibleName=fruit+" "+count;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        const TextFormatFlags line=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding;
        int inset=Math.Max(8,Width/13);
        int numberWidth=TextRenderer.MeasureText(e.Graphics,count,valueFont,Size.Empty,line).Width;
        var number=new Rectangle(Math.Max(inset,Width-inset-numberWidth),0,numberWidth,Math.Max(1,Height-4));
        TextRenderer.DrawText(e.Graphics,count,valueFont,number,valueColor,line|TextFormatFlags.Right);
        var name=new Rectangle(inset,0,Math.Max(1,number.Left-inset-5),number.Height);
        float fontSize=titleFont.Size;
        while(fontSize>7f && TextRenderer.MeasureText(e.Graphics,fruit,titleFont,Size.Empty,line).Width*fontSize/titleFont.Size>name.Width)
            fontSize-=.5f;
        using(var fitted=new Font(titleFont.FontFamily,fontSize,titleFont.Style))
            TextRenderer.DrawText(e.Graphics,fruit,fitted,name,fruitColor,line|TextFormatFlags.EndEllipsis);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) { titleFont.Dispose(); valueFont.Dispose(); }
        base.Dispose(disposing);
    }
}

sealed class SharpPhotoBox : PictureBox {
    readonly System.Windows.Forms.Timer sharpen=new System.Windows.Forms.Timer { Interval=120 };
    Bitmap preview;
    Image previewSource;
    Size previewSize;
    public PaintEventHandler Overlay { get; set; }
    public SharpPhotoBox() {
        DoubleBuffered=true;
        ResizeRedraw=true;
        sharpen.Tick+=(sender,e)=> {
            sharpen.Stop();
            if(Image==null || ClientSize.Width<2 || ClientSize.Height<2) return;
            RenderPreview(FitSize(),InterpolationMode.HighQualityBicubic);
            Invalidate();
        };
    }
    Size FitSize() {
        double scale=Math.Min((double)ClientSize.Width/Image.Width,(double)ClientSize.Height/Image.Height);
        return new Size(Math.Max(1,(int)Math.Round(Image.Width*scale)),Math.Max(1,(int)Math.Round(Image.Height*scale)));
    }
    void RenderPreview(Size size,InterpolationMode quality) {
        if(preview!=null) preview.Dispose();
        preview=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(preview)) {
            g.InterpolationMode=quality;
            g.PixelOffsetMode=quality==InterpolationMode.HighQualityBicubic ? PixelOffsetMode.HighQuality : PixelOffsetMode.Half;
            using(var attributes=new ImageAttributes()) {
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(Image,new Rectangle(Point.Empty,size),0,0,Image.Width,Image.Height,GraphicsUnit.Pixel,attributes);
            }
        }
        previewSource=Image;
        previewSize=size;
        isSharp=quality==InterpolationMode.HighQualityBicubic;
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(Image!=null && ClientSize.Width>1 && ClientSize.Height>1) {
            var size=FitSize();
            if(previewSource!=Image || preview==null) RenderPreview(size,InterpolationMode.Bilinear);
            int x=(ClientSize.Width-size.Width)/2,y=(ClientSize.Height-size.Height)/2;
            if(previewSize==size) e.Graphics.DrawImageUnscaled(preview,x,y);
            else e.Graphics.DrawImage(preview,new Rectangle(new Point(x,y),size));
            if(previewSize!=size || !sharpen.Enabled && previewSource==Image && !isSharp) {
                sharpen.Stop(); sharpen.Start();
            }
        }
        if(Overlay!=null) Overlay(this,e);
    }
    bool isSharp;
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        isSharp=false;
        if(sharpen!=null) sharpen.Stop();
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            sharpen.Dispose();
            if(preview!=null) preview.Dispose();
        }
        base.Dispose(disposing);
    }
}

partial class FruitTally : Form {
    static readonly string[] Names={"Яблоко","Банан","Груша","Апельсин","Мандарин"};
    static readonly string[] Keys={"apple","banana","pear","orange","mandarin"};
    static readonly decimal[] Rates={52,89,57,47,53};
    static readonly Color Pine=Color.FromArgb(19,61,49), Ink=Color.FromArgb(25,46,39),
        Muted=Color.FromArgb(68,85,91), Paper=Color.FromArgb(238,244,250);
    static readonly Color[] FruitColors={Color.FromArgb(184,57,56),Color.FromArgb(143,105,0),
        Color.FromArgb(48,115,62),Color.FromArgb(173,79,21),Color.FromArgb(175,91,35)};
    readonly FruitCountCard[] countCards=new FruitCountCard[4];
    readonly NumericUpDown[] weights=new NumericUpDown[5];
    readonly SharpPhotoBox photo=new SharpPhotoBox { Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(232,239,246) };
    readonly Label total=new Label { AutoSize=true };
    readonly Label status=new Label { AutoSize=true,Text="Выберите фото фруктов" };
    readonly ListBox history=new ListBox { Dock=DockStyle.Fill, BorderStyle=BorderStyle.None, IntegralHeight=false, BackColor=Color.FromArgb(246,249,252) };
    readonly Archive archive;
    Bitmap backdrop,scaledBackdrop;
    TableLayoutPanel windowLayout;
    readonly System.Windows.Forms.Timer finalLayout=new System.Windows.Forms.Timer { Interval=70 };
    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr window,IntPtr updateRect,IntPtr updateRegion,uint flags);
    const uint RedrawAfterResize=0x0001|0x0004|0x0080|0x0100;
    byte[] current;
    string filename;
    Button save,export;
    static Button ActionButton(string label,Action action,bool primary=false) {
        var b=new Button { Text=label,AutoSize=true,Height=36,Padding=new Padding(10,2,10,2),
            FlatStyle=FlatStyle.Flat,BackColor=primary ? Pine : Color.White,
            ForeColor=primary ? Color.White : Ink,Cursor=Cursors.Hand };
        b.FlatAppearance.BorderSize=0;
        b.Resize+=(sender,e)=> {
            if(b.Width<2 || b.Height<2) return;
            using(var path=GlassSurface.Rounded(b.ClientRectangle,10)) {
                var old=b.Region; b.Region=new Region(path); if(old!=null) old.Dispose();
            }
        };
        b.Click+=(sender,e)=> { try { action(); } catch(Exception ex) { MessageBox.Show(ex.Message,"FruitTally"); } };
        return b;
    }
    static Label Heading(string label) {
        return new Label { Text=label,AutoSize=true,Font=new Font("Segoe UI",12,FontStyle.Bold),
            ForeColor=Ink,Margin=new Padding(3,8,3,4) };
    }
    Control CountCard(int index) {
        var card=new FruitCountCard(Names[index],FruitColors[index],Ink);
        countCards[index]=card;
        return card;
    }
    FruitTally(Archive db) {
        archive=db;
        Text="FruitTally · Akbusat_AI"; Size=new Size(1160,800); MinimumSize=new Size(940,670);
        DoubleBuffered=true; Font=new Font("Segoe UI",10); BackColor=Paper; ForeColor=Ink; StartPosition=FormStartPosition.CenterScreen;
        var iconPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FruitTally.ico");
        if(File.Exists(iconPath)) Icon=new Icon(iconPath);
        var root=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=2,RowCount=4,BackColor=Color.Transparent };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,76)); root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,108));
        windowLayout=root;
        Controls.Add(root);
        finalLayout.Tick+=(sender,e)=> {
            finalLayout.Stop();
            if(!IsHandleCreated || WindowState==FormWindowState.Minimized) return;
            windowLayout.PerformLayout();
            RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,RedrawAfterResize);
        };
        ResizeEnd+=(sender,e)=>ScheduleLayoutRefresh();

        var bar=new GlassSurface(Color.FromArgb(159,255,255,255),20) { Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,
            Padding=new Padding(14,0,14,0),Margin=new Padding(3,0,3,12) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var mark=new PictureBox { Width=38,Height=38,Anchor=AnchorStyles.Left,SizeMode=PictureBoxSizeMode.Zoom };
        var logoPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FruitTally-logo.png");
        if(File.Exists(logoPath)) using(var logo=Image.FromFile(logoPath)) mark.Image=new Bitmap(logo);
        bar.Controls.Add(mark,0,0);
        bar.Controls.Add(new Label { Text="FruitTally",AutoSize=true,Anchor=AnchorStyles.Left,ForeColor=Ink,
            Font=new Font("Segoe UI",22,FontStyle.Bold),Margin=new Padding(7,0,12,0) },1,0);
        bar.Controls.Add(new Label { Text="Akbusat_AI",AutoSize=true,Anchor=AnchorStyles.Left,ForeColor=Muted },2,0);
        root.Controls.Add(bar,0,0); root.SetColumnSpan(bar,2);

        var imagePanel=new GlassSurface(Color.FromArgb(151,255,255,255),20) { Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,
            Margin=new Padding(3,0,9,8),Padding=new Padding(15,13,16,17) };
        imagePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        imagePanel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var photoActions=new TableLayoutPanel { Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,
            BackColor=Color.Transparent,Margin=new Padding(0,0,0,7) };
        photoActions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        photoActions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        photoActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        photoActions.Controls.Add(ActionButton("Открыть фото…",Open,true),0,0);
        photoActions.Controls.Add(ActionButton("Пересчитать",Analyze),1,0);
        status.AutoSize=false; status.AutoEllipsis=true; status.Dock=DockStyle.Fill; status.ForeColor=Muted;
        status.TextAlign=ContentAlignment.MiddleLeft; status.Margin=new Padding(10,0,0,0);
        photoActions.Controls.Add(status,2,0); imagePanel.Controls.Add(photoActions,0,0);
        imagePanel.Controls.Add(photo,0,1); root.Controls.Add(imagePanel,0,1);
        photo.Overlay=PaintFruit;

        var side=new GlassSurface(Color.FromArgb(158,255,255,255),20) { Dock=DockStyle.Fill,RowCount=1,ColumnCount=1,
            Padding=new Padding(14,8,12,11),Margin=new Padding(3,0,3,8) };
        var panel=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,BackColor=Color.Transparent,
            WrapContents=false,AutoScroll=true,Padding=new Padding(0),Margin=new Padding(0) };
        side.Controls.Add(panel,0,0); root.Controls.Add(side,1,1);
        panel.Controls.Add(Heading("Найденные фрукты"));
        var countGrid=new TableLayoutPanel { AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(0),BackColor=Color.Transparent };
        for(int i=0;i<countCards.Length;i++) countGrid.Controls.Add(CountCard(i),i%2,i/2);
        panel.Controls.Add(countGrid);
        visionSummary.ForeColor=Muted;
        panel.Controls.Add(visionSummary);
        var actions=new FlowLayoutPanel { AutoSize=true,Margin=new Padding(0,3,0,0) };
        save=ActionButton("Сохранить результат",Save,true); save.Enabled=false;
        actions.Controls.Add(save);
        panel.Controls.Add(actions);
        panel.Controls.Add(Heading("Калорийность"));
        total.Font=new Font("Segoe UI",17,FontStyle.Bold); total.ForeColor=Pine;
        panel.Controls.Add(total); UpdateTotal();
        panel.Controls.Add(new Label { Text="Уточнение массы съедобной части, г",AutoSize=true,ForeColor=Muted });
        for(int i=0;i<5;i++) {
            var row=new FlowLayoutPanel { AutoSize=true,Margin=new Padding(0) };
            row.Controls.Add(new Label { Width=94,Height=24,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Text=Names[i] });
            weights[i]=new NumericUpDown { Width=78,Maximum=100000,DecimalPlaces=1 };
            row.Controls.Add(weights[i]); row.Controls.Add(new Label { AutoSize=true,Text=Rates[i]+" ккал/100 г",ForeColor=Muted });
            weights[i].ValueChanged+=(sender,e)=>UpdateTotal(); panel.Controls.Add(row);
        }
        panel.Controls.Add(new Label { AutoSize=true,Text="USDA FoodData Central",ForeColor=Muted });
        var hb=new FlowLayoutPanel { Dock=DockStyle.Fill,AutoSize=true,BackColor=Color.Transparent };
        hb.Controls.Add(Heading("История"));
        hb.Controls.Add(ActionButton("Открыть запись",Restore));
        export=ActionButton("Экспорт JSON",Export); hb.Controls.Add(export);
        root.Controls.Add(hb,0,2); root.SetColumnSpan(hb,2);
        var archivePanel=new GlassSurface(Color.FromArgb(150,255,255,255),17) { Dock=DockStyle.Fill,
            RowCount=1,ColumnCount=1,Padding=new Padding(12,8,12,13) };
        archivePanel.Controls.Add(history,0,0); root.Controls.Add(archivePanel,0,3); root.SetColumnSpan(archivePanel,2);
        history.DoubleClick+=(sender,e)=>Restore();
        RefreshHistory();
    }
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        ScheduleLayoutRefresh();
    }
    void ScheduleLayoutRefresh() {
        if(finalLayout==null || windowLayout==null || IsDisposed || Disposing) return;
        finalLayout.Stop();
        if(WindowState!=FormWindowState.Minimized) finalLayout.Start();
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        PaintBackdrop(e.Graphics,Point.Empty);
    }
    internal void PaintBackdrop(Graphics graphics,Point offset) {
        var area=ClientRectangle;
        if(area.Width<2 || area.Height<2) return;
        if(backdrop==null) backdrop=CreateBackdrop();
        if(scaledBackdrop==null || scaledBackdrop.Size!=area.Size) {
            if(scaledBackdrop!=null) scaledBackdrop.Dispose();
            scaledBackdrop=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(scaledBackdrop)) {
                g.InterpolationMode=InterpolationMode.Bilinear;
                g.DrawImage(backdrop,area);
            }
        }
        graphics.DrawImageUnscaled(scaledBackdrop,-offset.X,-offset.Y);
    }
    static Bitmap CreateBackdrop() {
        const int width=640,height=400;
        var image=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(image)) {
            var area=new Rectangle(0,0,width,height);
            using(var gradient=new LinearGradientBrush(area,Color.FromArgb(217,234,247),Color.FromArgb(218,222,247),30f))
                g.FillRectangle(gradient,area);
            Glow(g,new Rectangle(-width/3,-height/3,width,height),Color.FromArgb(72,232,207,157));
            Glow(g,new Rectangle(width/3,-height/4,width,height),Color.FromArgb(121,158,136,234));
            Glow(g,new Rectangle(-width/4,height/3,width,height),Color.FromArgb(133,111,222,191));
            Glow(g,new Rectangle(width/2,height/2,width,height),Color.FromArgb(115,244,181,182));
        }
        return image;
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            finalLayout.Stop();
            finalLayout.Dispose();
            if(backdrop!=null) { backdrop.Dispose(); backdrop=null; }
            if(scaledBackdrop!=null) { scaledBackdrop.Dispose(); scaledBackdrop=null; }
        }
        base.Dispose(disposing);
    }
    static void Glow(Graphics graphics,Rectangle bounds,Color center) {
        using(var path=new GraphicsPath()) {
            path.AddEllipse(bounds);
            using(var glow=new PathGradientBrush(path)) {
                glow.CenterColor=center;
                glow.SurroundColors=new[]{Color.FromArgb(0,center)};
                graphics.FillPath(glow,path);
            }
        }
    }
    static decimal Energy(decimal grams,decimal rate) { return grams*rate/100m; }
    static readonly decimal[] ReferenceGrams={182,118,178,131};
    static void ApplyReferencePortion(FruitEstimate item) {
        int index=Array.IndexOf(Keys,item.fruit);
        item.referenceGrams=ReferenceGrams[index];
        item.referenceKcal=Energy(ReferenceGrams[index],Rates[index]);
    }
    decimal EffectiveGrams(int index) {
        if(weights[index]==null) return 0;
        if(weights[index].Value>0 || detected==null) return weights[index].Value;
        return detected.Where(f=>f.fruit==Keys[index]).Sum(f=>f.referenceGrams??0);
    }
    void AllocateEnteredPortions() {
        if(detected==null) return;
        foreach(var fruit in detected) {
            fruit.allocatedGrams=null;
            fruit.allocatedKcal=null;
        }
        var image=photo.Image;
        if(image==null) return;
        for(int i=0;i<Keys.Length;i++) {
            if(weights[i]==null || weights[i].Value<=0) continue;
            string key=Keys[i];
            var fruits=detected.Where(f=>f.fruit==key).ToArray();
            if(fruits.Length==0) continue;

            // Pixel dimensions account for the aspect ratio of the oriented photo.
            var scores=fruits.Select(f=> {
                var box=f.box;
                decimal shortSide=Math.Min((decimal)(box[2]-box[0])*image.Width,
                                           (decimal)(box[3]-box[1])*image.Height);
                return shortSide*shortSide;
            }).ToArray();
            decimal scoreTotal=scores.Sum();
            if(scoreTotal<=0) continue;
            decimal previous=0, cumulative=0, entered=weights[i].Value;
            for(int j=0;j<fruits.Length;j++) {
                cumulative+=scores[j];
                decimal boundary=Math.Round(entered*cumulative/scoreTotal,1);
                decimal grams=boundary-previous;
                fruits[j].allocatedGrams=grams;
                fruits[j].allocatedKcal=Energy(grams,Rates[i]);
                previous=boundary;
            }
        }
    }
    void UpdateTotal() {
        decimal sum=0;
        for(int i=0;i<5;i++) if(weights[i]!=null) sum+=Energy(EffectiveGrams(i),Rates[i]);
        total.Text="Итого: "+sum.ToString("0.#")+" ккал";
        AllocateEnteredPortions();
        UpdateVisionSummary();
    }
    static RotateFlipType PhotoOrientation(Image img) {
        const int ExifOrientation=0x0112;
        if(!img.PropertyIdList.Contains(ExifOrientation)) return RotateFlipType.RotateNoneFlipNone;
        var value=img.GetPropertyItem(ExifOrientation).Value;
        if(value.Length<2) return RotateFlipType.RotateNoneFlipNone;
        switch(value[0]==0 ? value[1] : value[0]) {
            case 2: return RotateFlipType.RotateNoneFlipX;
            case 3: return RotateFlipType.Rotate180FlipNone;
            case 4: return RotateFlipType.Rotate180FlipX;
            case 5: return RotateFlipType.Rotate90FlipX;
            case 6: return RotateFlipType.Rotate90FlipNone;
            case 7: return RotateFlipType.Rotate270FlipX;
            case 8: return RotateFlipType.Rotate270FlipNone;
            default: return RotateFlipType.RotateNoneFlipNone;
        }
    }
    void Preview(byte[] bytes,string name,bool orient=false) {
        using(var stream=new MemoryStream(bytes))
        using(var img=Image.FromStream(stream,true,true)) {
            if(!img.RawFormat.Equals(ImageFormat.Jpeg) && !img.RawFormat.Equals(ImageFormat.Png)) throw new InvalidDataException("Выберите изображение JPEG или PNG.");
            var format=img.RawFormat;
            var display=new Bitmap(img);
            var rotation=orient ? PhotoOrientation(img) : RotateFlipType.RotateNoneFlipNone;
            if(rotation!=RotateFlipType.RotateNoneFlipNone) {
                display.RotateFlip(rotation);
                using(var normalized=new MemoryStream()) {
                    if(format.Equals(ImageFormat.Jpeg)) {
                        var jpeg=ImageCodecInfo.GetImageEncoders().First(codec=>codec.FormatID==ImageFormat.Jpeg.Guid);
                        using(var options=new EncoderParameters(1)) {
                            options.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,95L);
                            display.Save(normalized,jpeg,options);
                        }
                    } else display.Save(normalized,format);
                    bytes=normalized.ToArray();
                }
            }
            var old=photo.Image; photo.Image=display; if(old!=null) old.Dispose();
        }
        analysisVersion++; ShowDetections(null);
        current=bytes; filename=name; status.Text=name; save.Enabled=true;
    }
    void Open() {
        using(var dlg=new OpenFileDialog { Filter="Фото JPEG и PNG|*.jpg;*.jpeg;*.png" }) {
            if(dlg.ShowDialog()!=DialogResult.OK) return;
            Preview(File.ReadAllBytes(dlg.FileName),Path.GetFileName(dlg.FileName),true);
            foreach(var w in weights) w.Value=0;
            Analyze();
        }
    }
    static string SelectedModel { get { return File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"best.pt")) ? "YOLO/best.pt" : Model; } }
    void RefreshHistory() { history.DataSource=archive.History(); export.Enabled=history.Items.Count>0; }
    void Save() {
        var parts=Keys.Select((k,i)=>new Portion { fruit=k,name=Names[i],grams=EffectiveGrams(i),estimated=weights[i].Value==0 && EffectiveGrams(i)>0,kcalPer100g=Rates[i],kcal=Energy(EffectiveGrams(i),Rates[i]) }).ToArray();
        var card=new Card { id=Guid.NewGuid().ToString("N"),created=DateTimeOffset.Now.ToString("o"),filename=filename,portions=parts,totalKcal=parts.Sum(p=>p.kcal) };
        card.fruits=detected; card.visionModel=detected==null ? null : SelectedModel; card.detectionStatus=detected==null ? "not_analyzed" : "analyzed";
        archive.Save(card,current); RefreshHistory(); status.Text="Сохранено: "+filename;
    }
    void Restore() {
        var card=history.SelectedItem as Card; if(card==null) return;
        Preview(File.ReadAllBytes(archive.Photo(card)),card.filename);
        ShowDetections(card.fruits);
        for(int i=0;i<5;i++) {
            var portion=card.portions.Single(p=>p.fruit==Keys[i]);
            weights[i].Value=portion.estimated ? 0 : portion.grams;
        }
    }
    void Export() {
        var card=history.SelectedItem as Card; if(card==null) return;
        using(var dlg=new SaveFileDialog { Filter="JSON|*.json",FileName="FruitTally-"+card.id.Substring(0,8)+".json" })
            if(dlg.ShowDialog()==DialogResult.OK) File.WriteAllText(dlg.FileName,Archive.Json.Serialize(card),new System.Text.UTF8Encoding(false));
    }
    [STAThread] public static int Main(string[] args) {
        Application.EnableVisualStyles();
        if(args.Length==3 && args[0]=="--analyze") {
            try {
                var result=Infer(File.ReadAllBytes(args[1]));
                string json=Archive.Json.Serialize(new { model=SelectedModel, fruits=result });
                using(var output=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write))
                using(var writer=new StreamWriter(output,new System.Text.UTF8Encoding(false))) writer.Write(json);
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        if(args.Length==2 && args[0]=="--self-test") {
            using(var a=new Archive(args[1])) using(var f=new FruitTally(a)) {
                using(var bitmap=new Bitmap(8,8)) using(var stream=new MemoryStream()) {
                    bitmap.Save(stream,ImageFormat.Png); f.Preview(stream.ToArray(),"test.png");
                }
                f.ShowDetections(Decode("{\"fruits\":[{\"fruit\":\"banana\",\"size\":\"medium\",\"box\":[10,20,300,400],\"low_g\":90,\"high_g\":130}]}")); f.weights[1].Value=50; f.weights[4].Value=100; f.Save();
            }
            using(var a=new Archive(args[1])) using(var f=new FruitTally(a)) {
                f.Restore(); var c=a.History().First();
                if(c.fruits.Length!=1 || c.fruits[0].high_kcal!=116 || f.detected[0].low_kcal!=80 || c.totalKcal!=97.5m || f.photo.Image.Width!=8 || f.weights[4].Value!=100 || Archive.Json.Deserialize<Card>(Archive.Json.Serialize(c)).totalKcal!=97.5m) return 1;
                var apple=new FruitEstimate {fruit="apple",confidence=.9,box=new[]{0,0,500,500}};
                var banana=new FruitEstimate {fruit="banana",confidence=.8,box=new[]{500,500,1000,1000}};
                ApplyReferencePortion(apple); ApplyReferencePortion(banana);
                foreach(var w in f.weights) w.Value=0;
                f.ShowDetections(new[]{apple,banana}); f.Save();
                if(a.History().First().totalKcal!=199.66m) return 2;
                f.weights[0].Value=100; f.Save(); f.Restore();
                var adjusted=a.History().First();
                if(adjusted.fruits[0].allocatedGrams!=100m || adjusted.fruits[0].allocatedKcal!=52m ||
                   adjusted.fruits[1].allocatedGrams.HasValue) return 4;
                if(adjusted.totalKcal!=157.02m || !adjusted.portions[1].estimated ||
                   f.weights[0].Value!=100 || f.weights[1].Value!=0 || f.EffectiveGrams(1)!=118) return 3;
                var smallApple=new FruitEstimate {fruit="apple",confidence=.9,box=new[]{500,500,750,750}};
                ApplyReferencePortion(smallApple);
                f.ShowDetections(new[]{apple,smallApple});
                if(apple.allocatedGrams!=80m || smallApple.allocatedGrams!=20m ||
                   apple.allocatedKcal+smallApple.allocatedKcal!=52m) return 5;
                f.weights[0].Value=0;
                if(apple.allocatedGrams.HasValue || smallApple.allocatedGrams.HasValue ||
                   f.EffectiveGrams(0)!=364m) return 6;
            }
            return 0;
        }
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FruitTally");
        using(var archive=new Archive(folder)) using(var form=new FruitTally(archive)) Application.Run(form);
        return 0;
    }
}
