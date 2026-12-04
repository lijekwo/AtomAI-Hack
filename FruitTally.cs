using System;
using System.IO;
using System.Linq;
using System.Drawing;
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

partial class FruitTally : Form {
    static readonly string[] Names={"Яблоко","Банан","Груша","Апельсин","Мандарин"};
    static readonly string[] Keys={"apple","banana","pear","orange","mandarin"};
    static readonly decimal[] Rates={52,89,57,47,53};
    readonly NumericUpDown[] weights=new NumericUpDown[5];
    readonly PictureBox photo=new PictureBox { Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(234,239,234) };
    readonly Label total=new Label { AutoSize=true };
    readonly Label status=new Label { AutoSize=true,Text="Выберите фото бокса" };
    readonly ListBox history=new ListBox { Dock=DockStyle.Fill };
    readonly Archive archive;
    byte[] current;
    string filename;
    Button save,export;
    static Button ActionButton(string label,Action action) {
        var b=new Button { Text=label, AutoSize=true,Height=32 };
        b.Click+=(s,e)=> { try { action(); } catch(Exception ex) { MessageBox.Show(ex.Message,"FruitTally"); } };
        return b;
    }
    FruitTally(Archive db) {
        archive=db;
        Text="FruitTally · Фруктовые боксы"; Size=new Size(1020,710); MinimumSize=new Size(850,600);
        Font=new Font("Segoe UI",10); StartPosition=FormStartPosition.CenterScreen;
        var root=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=2,RowCount=4 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,110));
        Controls.Add(root);
        var bar=new FlowLayoutPanel { Dock=DockStyle.Fill,AutoSize=true };
        bar.Controls.Add(ActionButton("Открыть фото…",Open)); bar.Controls.Add(status);
        root.Controls.Add(bar,0,0); root.SetColumnSpan(bar,2); root.Controls.Add(photo,0,1);
        var panel=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8) };
        root.Controls.Add(panel,1,1);
        panel.Controls.Add(visionSummary);
        panel.Controls.Add(ActionButton("Повторить анализ",Analyze));
        photo.Paint+=PaintFruit;
        panel.Controls.Add(new Label { Text="Уточнение: масса съедобной части, г",AutoSize=true,Font=new Font(Font,FontStyle.Bold) });
        for(int i=0;i<5;i++) {
            var row=new FlowLayoutPanel { AutoSize=true };
            row.Controls.Add(new Label { Width=85,Text=Names[i] });
            weights[i]=new NumericUpDown { Width=78,Maximum=100000,DecimalPlaces=1 };
            row.Controls.Add(weights[i]); row.Controls.Add(new Label { AutoSize=true,Text=Rates[i]+" ккал/100 г" });
            weights[i].ValueChanged+=(s,e)=>UpdateTotal(); panel.Controls.Add(row);
        }
        panel.Controls.Add(total); UpdateTotal();
        panel.Controls.Add(new Label { AutoSize=true,Text="Источник: USDA FoodData Central" });
        
        save=ActionButton("Сохранить карточку",Save); save.Enabled=false; panel.Controls.Add(save);
        var hb=new FlowLayoutPanel { Dock=DockStyle.Fill,AutoSize=true };
        hb.Controls.Add(new Label { AutoSize=true,Text="История боксов" });
        hb.Controls.Add(ActionButton("Открыть запись",Restore));
        export=ActionButton("Экспорт записи в JSON",Export); hb.Controls.Add(export);
        root.Controls.Add(hb,0,2); root.SetColumnSpan(hb,2); root.Controls.Add(history,0,3); root.SetColumnSpan(history,2);
        RefreshHistory();
    }
    static decimal Energy(decimal grams,decimal rate) { return grams*rate/100m; }
    static readonly decimal[] ReferenceGrams={182,118,178,131};
    static void ApplyReferencePortion(FruitEstimate item) {
        int index=Array.IndexOf(Keys,item.fruit);
        item.referenceGrams=ReferenceGrams[index];
        item.referenceKcal=Energy(ReferenceGrams[index],Rates[index]);
    }
    decimal EffectiveGrams(int index) {
        if(weights[index].Value>0 || detected==null) return weights[index].Value;
        return detected.Where(f=>f.fruit==Keys[index]).Sum(f=>f.referenceGrams??0);
    }
    void UpdateTotal() {
        decimal sum=0;
        for(int i=0;i<5;i++) if(weights[i]!=null) sum+=Energy(EffectiveGrams(i),Rates[i]);
        total.Text="Итого: "+sum.ToString("0.#")+" ккал";
    }
    void Preview(byte[] bytes,string name) {
        using(var stream=new MemoryStream(bytes))
        using(var img=Image.FromStream(stream,true,true)) {
            if(!img.RawFormat.Equals(ImageFormat.Jpeg) && !img.RawFormat.Equals(ImageFormat.Png)) throw new InvalidDataException("Выберите изображение JPEG или PNG.");
            var old=photo.Image; photo.Image=new Bitmap(img); if(old!=null) old.Dispose();
        }
        analysisVersion++; ShowDetections(null);
        current=bytes; filename=name; status.Text=name; save.Enabled=true;
    }
    void Open() {
        using(var dlg=new OpenFileDialog { Filter="Фото JPEG и PNG|*.jpg;*.jpeg;*.png" }) {
            if(dlg.ShowDialog()!=DialogResult.OK) return;
            Preview(File.ReadAllBytes(dlg.FileName),Path.GetFileName(dlg.FileName));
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
                if(adjusted.totalKcal!=157.02m || !adjusted.portions[1].estimated ||
                   f.weights[0].Value!=100 || f.weights[1].Value!=0 || f.EffectiveGrams(1)!=118) return 3;
            }
            return 0;
        }
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FruitTally");
        using(var archive=new Archive(folder)) using(var form=new FruitTally(archive)) Application.Run(form);
        return 0;
    }
}
