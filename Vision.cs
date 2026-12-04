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
    readonly Label visionSummary=new Label { AutoSize=true,MaximumSize=new Size(335,0),Text="Оценка по фото" };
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
        string encoded;
        using(var input=new MemoryStream(bytes))
        using(var image=Image.FromStream(input))
        using(var outStream=new MemoryStream()) {
            double scale=Math.Min(1,1280d/Math.Max(image.Width,image.Height));
            using(var scaled=new Bitmap(image,Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)))) scaled.Save(outStream,ImageFormat.Jpeg);
            encoded=Convert.ToBase64String(outStream.ToArray());
        }
        var serializer=new JavaScriptSerializer { MaxJsonLength=int.MaxValue };
        string body=serializer.Serialize(new { model=Model, prompt=Prompt, images=new[]{encoded}, stream=false, think=false, format=ResponseSchema(), options=new { temperature=0, num_ctx=8192 } });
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
        detected=fruits; photo.Invalidate();
        if(fruits==null) { visionSummary.Text="Оценки по фото пока нет."; return; }
        if(fruits.Length==0) { visionSummary.Text="Целевых фруктов не найдено."; return; }
        var lines=fruits.Select((f,i)=>String.Format("#{0} {1} · {2} · ≈{3}–{4} ккал",i+1,Names[Array.IndexOf(Keys,f.fruit)],SizeLabel(f.size),f.low_kcal,f.high_kcal));
        var counts=fruits.GroupBy(f=>f.fruit).Select(g=>Names[Array.IndexOf(Keys,g.Key)]+" × "+g.Count());
        visionSummary.Text=String.Join(", ",counts)+Environment.NewLine+String.Join(Environment.NewLine,lines)+Environment.NewLine+String.Format("Всего {0} шт. · ≈{1}–{2} ккал",fruits.Length,fruits.Sum(f=>f.low_kcal),fruits.Sum(f=>f.high_kcal));
    }
    void PaintFruit(object sender,PaintEventArgs e) {
        if(photo.Image==null || detected==null) return;
        float scale=Math.Min((float)photo.ClientSize.Width/photo.Image.Width,(float)photo.ClientSize.Height/photo.Image.Height);
        float w=photo.Image.Width*scale,h=photo.Image.Height*scale;
        float left=(photo.ClientSize.Width-w)/2,top=(photo.ClientSize.Height-h)/2;
        using(var pen=new Pen(Color.DarkGreen,2)) {
            for(int i=0;i<detected.Length;i++) {
                var f=detected[i]; int[] b=f.box;
                float x=left+b[0]*w/1000,y=top+b[1]*h/1000;
                e.Graphics.DrawRectangle(pen,x,y,(b[2]-b[0])*w/1000,(b[3]-b[1])*h/1000);
                string label="#"+(i+1)+" "+Names[Array.IndexOf(Keys,f.fruit)];
                var dim=e.Graphics.MeasureString(label,Font);
                e.Graphics.FillRectangle(Brushes.DarkGreen,x,y,dim.Width,dim.Height);
                e.Graphics.DrawString(label,Font,Brushes.White,x,y);
            }
        }
    }
}
