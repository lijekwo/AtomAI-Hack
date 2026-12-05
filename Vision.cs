using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

public class FruitEstimate {
    public double? confidence;
    public decimal? referenceGrams, referenceKcal;
    public decimal? allocatedGrams, allocatedKcal;
    public string fruit, size;
    public int[] box;
    public int low_g, high_g, low_kcal, high_kcal;
}
partial class FruitTally {
    const string Model="qwen3-vl:4b";
    const string Prompt="Find every distinguishable real whole apple, banana, pear and orange. Ignore mandarins, lemons, fruit slices, pictures of fruit and reflections. Include whole fruit partly outside the frame. Each fruit has its own tight box around visible pixels, including each distinguishable banana in a bunch. Box coordinates are [xmin,ymin,xmax,ymax] normalized to 0..1000. Estimate a plausible edible portion interval in grams for each fruit. With ambiguous scale use size unknown and a broad typical interval. Return an empty fruits array for no targets.";
    static object ResponseSchema() {
        var gram=new { type="integer", minimum=1, maximum=10000 };
        var item=new {
            type="object", additionalProperties=false,
            required=new[]{"fruit","box","size","low_g","high_g"},
            properties=new {
                fruit=new { type="string", @enum=new[]{"apple","banana","pear","orange"} },
                box=new { type="array", minItems=4,maxItems=4,items=new { type="integer",minimum=0,maximum=1000 } },
                size=new { type="string", @enum=new[]{"small","medium","large","unknown"} },
                low_g=gram, high_g=gram
            }
        };
        return new { type="object", additionalProperties=false, required=new[]{"fruits"},
                     properties=new { fruits=new { type="array",items=item } } };
    }
    class Reply { public string response { get; set; } public bool done { get; set; } public string done_reason { get; set; } }
    class Result { public FruitEstimate[] fruits { get; set; } }
    readonly TextBox visionSummary=new TextBox { Width=300,Height=85,Multiline=true,ReadOnly=true,
        ScrollBars=ScrollBars.Vertical,BackColor=Color.FromArgb(244,248,252),BorderStyle=BorderStyle.None,
        Text="Оценка по фото",TabStop=false };
    FruitEstimate[] detected;
    int analysisVersion;
    static FruitEstimate[] Decode(string json) {
        var result=Archive.Json.Deserialize<Result>(json);
        if(result==null || result.fruits==null) throw new InvalidDataException("Модель вернула неполный результат.");
        foreach(var f in result.fruits) {
            int i=f==null ? -1 : Array.IndexOf(Keys,f.fruit);
            if(i<0 || f.box==null || f.box.Length!=4 || f.box.Any(x=>x<0 || x>1000) ||
                f.box[2]<=f.box[0] || f.box[3]<=f.box[1] || f.low_g<=0 || f.high_g<f.low_g || f.high_g>10000)
                throw new InvalidDataException("Модель вернула некорректную рамку или массу.");
            f.low_kcal=(int)Math.Floor(f.low_g*Rates[i]/100);
            f.high_kcal=(int)Math.Ceiling(f.high_g*Rates[i]/100);
        }
        return result.fruits;
    }
    static FruitEstimate[] Infer(byte[] bytes) {
        if(File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"best.pt"))) return InferYolo(bytes);
        string encoded;
        using(var input=new MemoryStream(bytes))
        using(var image=Image.FromStream(input))
        using(var outStream=new MemoryStream()) {
            double scale=Math.Min(1,1280d/Math.Max(image.Width,image.Height));
            using(var scaled=new Bitmap(image,Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)))) scaled.Save(outStream,ImageFormat.Jpeg);
            encoded=Convert.ToBase64String(outStream.ToArray());
        }
        var serializer=new JavaScriptSerializer { MaxJsonLength=int.MaxValue };
        // This installed Qwen thinking variant needs an explicit assistant turn with thinking closed.
        string prompt="<|im_start|>user\n[img-0]"+Prompt+
            "<|im_end|>\n<|im_start|>assistant\n<think>\n</think>\n";
        string body=serializer.Serialize(new { model=Model, prompt=prompt, raw=true,
            images=new[]{encoded}, stream=false, think=false, format=ResponseSchema(),
            options=new { temperature=0, num_ctx=8192, num_predict=1024 } });
        var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/generate");
        req.Proxy=null; req.AllowAutoRedirect=false; req.Method="POST"; req.ContentType="application/json"; req.Timeout=300000; req.ReadWriteTimeout=300000;
        byte[] payload=Encoding.UTF8.GetBytes(body);
        using(var stream=req.GetRequestStream()) stream.Write(payload,0,payload.Length);
        using(var response=req.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream())) {
            var reply=serializer.Deserialize<Reply>(reader.ReadToEnd());
            if(reply==null || !reply.done || reply.done_reason=="length") throw new InvalidDataException("Модель не завершила анализ.");
            return Decode(reply.response);
        }
    }
    static FruitEstimate[] InferYolo(byte[] bytes) {
        var folder=AppDomain.CurrentDomain.BaseDirectory;
        var python=Environment.GetEnvironmentVariable("FRUITTALLY_PYTHON");
        if(String.IsNullOrEmpty(python)) python=Path.Combine(folder,"training",".venv","Scripts","python.exe");
        var start=new System.Diagnostics.ProcessStartInfo(python,"-X utf8 yolo_desktop.py") {
            WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true };
        using(var process=System.Diagnostics.Process.Start(start)) {
            var output=process.StandardOutput.ReadToEndAsync();
            var error=process.StandardError.ReadToEndAsync();
            process.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
            process.StandardInput.Close();
            if(!process.WaitForExit(120000)) { process.Kill(); throw new TimeoutException("YOLO: timeout"); }
            if(process.ExitCode!=0) throw new InvalidDataException(error.Result);
            var items=Archive.Json.Deserialize<Result>(output.Result).fruits;
            foreach(var item in items) ApplyReferencePortion(item);
            return items;
        }
    }
    async void Analyze() {
        if(current==null) return;
        int version=++analysisVersion;
        byte[] bytes=current;
        ShowDetections(null); save.Enabled=false; visionSummary.Text="Анализ фото…";
        try {
            var fruits=await Task.Run(()=>Infer(bytes));
            if(version==analysisVersion && !IsDisposed) ShowDetections(fruits);
        } catch(Exception ex) {
            if(version==analysisVersion && !IsDisposed) visionSummary.Text=ex is WebException ?
                "Нет ответа от локальной модели. Запустите Setup-Model.cmd, затем повторите анализ. "+ex.Message : ex.Message;
        } finally { if(version==analysisVersion && !IsDisposed) save.Enabled=true; }
    }
    static string SizeLabel(string size) {
        switch(size) { case "small": return "мелкий"; case "medium": return "средний"; case "large": return "крупный"; default: return "размер неясен"; }
    }
    void ShowDetections(FruitEstimate[] fruits) {
        detected=fruits; UpdateTotal(); photo.Invalidate();
        for(int i=0;i<countCards.Length;i++) {
            string key=Keys[i];
            countCards[i].SetCount(fruits==null ? "—" : fruits.Count(f=>f.fruit==key).ToString());
        }
    }
    void UpdateVisionSummary() {
        var fruits=detected;
        if(fruits==null) { visionSummary.Text="Оценки по фото пока нет."; return; }
        if(fruits.Length==0) { visionSummary.Text="Целевых фруктов не найдено."; return; }
        if(fruits.All(f=>f.confidence.HasValue) || fruits.Any(f=>f.allocatedGrams.HasValue)) {
            var descriptions=fruits.Select((f,i)=> {
                string label=String.Format("#{0} {1}",i+1,Names[Array.IndexOf(Keys,f.fruit)]);
                if(f.confidence.HasValue) label+=String.Format(" · {0:P0}",f.confidence);
                if(f.allocatedKcal.HasValue)
                    return label+String.Format(" · ≈{0:0.#} ккал ({1:0.#} г из введённой массы)",f.allocatedKcal,f.allocatedGrams);
                if(f.referenceKcal.HasValue)
                    return label+String.Format(" · ≈{0:0} ккал ({1} г типовая порция)",f.referenceKcal,f.referenceGrams);
                return label+String.Format(" · ≈{0}–{1} ккал",f.low_kcal,f.high_kcal);
            });
            visionSummary.Text=String.Join(Environment.NewLine,descriptions);
            return;
        }
        var lines=fruits.Select((f,i)=>String.Format("#{0} {1} · {2} · ≈{3}–{4} ккал",i+1,Names[Array.IndexOf(Keys,f.fruit)],SizeLabel(f.size),f.low_kcal,f.high_kcal));
        var counts=fruits.GroupBy(f=>f.fruit).Select(g=>Names[Array.IndexOf(Keys,g.Key)]+" × "+g.Count());
        visionSummary.Text=String.Join(", ",counts)+Environment.NewLine+String.Join(Environment.NewLine,lines)+Environment.NewLine+String.Format("Всего {0} шт. · ≈{1}–{2} ккал",fruits.Length,fruits.Sum(f=>f.low_kcal),fruits.Sum(f=>f.high_kcal));
    }
    void PaintFruit(object sender,PaintEventArgs e) {
        if(photo.Image==null) {
            using(var font=new Font("Segoe UI",16,FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics,"Откройте фото фруктов",font,photo.ClientRectangle,Muted,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            return;
        }
        if(detected==null) return;
        float scale=Math.Min((float)photo.ClientSize.Width/photo.Image.Width,(float)photo.ClientSize.Height/photo.Image.Height);
        float w=photo.Image.Width*scale,h=photo.Image.Height*scale;
        float left=(photo.ClientSize.Width-w)/2,top=(photo.ClientSize.Height-h)/2;
        using(var pen=new Pen(Pine,2)) {
            for(int i=0;i<detected.Length;i++) {
                var f=detected[i]; int[] b=f.box;
                float x=left+b[0]*w/1000,y=top+b[1]*h/1000;
                pen.Color=FruitColors[Array.IndexOf(Keys,f.fruit)];
                e.Graphics.DrawRectangle(pen,x,y,(b[2]-b[0])*w/1000,(b[3]-b[1])*h/1000);
                string label="#"+(i+1)+" "+Names[Array.IndexOf(Keys,f.fruit)];
                var dim=e.Graphics.MeasureString(label,Font);
                using(var background=new SolidBrush(pen.Color)) e.Graphics.FillRectangle(background,x,y,dim.Width,dim.Height);
                e.Graphics.DrawString(label,Font,Brushes.White,x,y);
            }
        }
    }
}
