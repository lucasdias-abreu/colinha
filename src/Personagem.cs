// O personagem: a arte vem de base.png (sem olhos) e as expressões são desenhadas aqui.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Colinha
{
    public enum Humor { Normal, Copiou, Colou, Link, Cor, Dormindo, Acordou, Sigiloso, Susto, Tonto, Procurando }

    public class Pose
    {
        public float AbreE = 1, AbreD = 1;      // 0 = fechado, 1 = aberto
        public float DX, DY;                    // para onde olha, de -1 a 1
        public float Pulo, Tamanho = 1, Palpebra;
        public float PataE, PataD;              // 1 = cobrindo o olho
        public float Giro = -1, Zzz = -1;       // negativos = desligados
        public bool Boca;
        public Color Olhos = Color.White;
    }

    public static class Personagem
    {
        static readonly Image Base = Image.FromStream(typeof(Personagem).Assembly.GetManifestResourceStream("base.png"));

        static float Onda(double ms, double inicio, double fim)
        {
            return ms <= inicio || ms >= fim ? 0 : (float)Math.Sin((ms - inicio) / (fim - inicio) * Math.PI);
        }

        static float Rampa(double ms, double inicio, double fim)
        {
            double t = Math.Max(0, Math.Min(1, (ms - inicio) / (fim - inicio)));
            return (float)(t * t * (3 - 2 * t));
        }

        public static bool Tarde(DateTime d) { return d.Hour >= 23 || d.Hour < 5; }

        // ms = tempo desde o começo da reação
        public static Pose Posar(Humor h, double ms, Color cor, bool tarde)
        {
            var p = new Pose { Palpebra = tarde ? 0.42f : 0 };
            switch (h)
            {
                case Humor.Copiou:
                case Humor.Link:
                case Humor.Cor:
                    p.Pulo = Onda(ms, 0, 380);
                    p.AbreE = p.AbreD = 1 - Onda(ms, 380, 620);
                    if (h == Humor.Link) p.DX = Rampa(ms, 600, 800) - Rampa(ms, 1350, 1550);
                    if (h == Humor.Cor) { p.Olhos = cor; p.Palpebra = 0; }
                    break;
                case Humor.Colou:
                    p.AbreD = 1 - (Rampa(ms, 80, 200) - Rampa(ms, 650, 780));
                    p.Palpebra = 0;
                    break;
                case Humor.Dormindo:
                    p.AbreE = p.AbreD = 1 - Rampa(ms, 0, 350);
                    p.Zzz = (float)(ms / 1500 % 1);
                    break;
                case Humor.Acordou:
                    p.AbreE = p.AbreD = Rampa(ms, 100, 350);
                    p.Pulo = Onda(ms, 350, 700);
                    p.Palpebra = 0;
                    break;
                case Humor.Sigiloso:
                    p.PataE = p.PataD = Rampa(ms, 0, 260);
                    p.PataD -= 0.55f * Onda(ms, 1150, 1750);  // espiadinha
                    p.Palpebra = 0;
                    break;
                case Humor.Susto:
                    p.Tamanho = 1 + 0.28f * Rampa(ms, 0, 120);
                    p.DX = ms < 700 ? (float)Math.Sin(ms / 18) * 0.25f : 0;
                    p.Pulo = Onda(ms, 0, 260);
                    p.Boca = true; p.Palpebra = 0;
                    break;
                case Humor.Tonto:
                    p.Giro = (float)(ms / 700 % 1);
                    p.DX = (float)Math.Sin(ms / 260) * 0.4f;
                    p.Palpebra = 0;
                    break;
                case Humor.Procurando:
                    p.DX = (float)Math.Max(-1, Math.Min(1, 1.6 * Math.Sin(ms / 520)));
                    p.DY = -0.2f;
                    break;
            }
            return p;
        }

        // Desenha no quadrado r. As medidas abaixo são as da arte original, de 256 x 256.
        public static void Desenhar(Graphics g, RectangleF r, Pose p)
        {
            var estado = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(r.X, r.Y - p.Pulo * r.Height * 0.17f);
            g.ScaleTransform(r.Width / 256f, r.Height / 256f);
            g.DrawImage(Base, new Rectangle(0, 0, 256, 256));

            Olho(g, 84.5f, p.AbreE, p);
            Olho(g, 172f, p.AbreD, p);
            if (p.Boca) using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, 118, 214, 21, 24);
            Pata(g, 84.5f, p.PataE);
            Pata(g, 172f, p.PataD);
            if (p.Zzz >= 0) Sono(g, p.Zzz);
            g.Restore(estado);
        }

        static void Olho(Graphics g, float cx, float abre, Pose p)
        {
            float x = cx + p.DX * 20, y = 187.5f + p.DY * 16, w = 39 * p.Tamanho, h = 52 * p.Tamanho;
            if (p.Giro >= 0)
            {
                var pontos = new PointF[40];
                for (int k = 0; k < pontos.Length; k++)
                {
                    double a = k * 0.36 + p.Giro * 2 * Math.PI, raio = 1 + k * 0.68;
                    pontos[k] = new PointF(x + (float)(Math.Cos(a) * raio), y + (float)(Math.Sin(a) * raio));
                }
                using (var caneta = Redonda(Color.White, 6.5f)) g.DrawCurve(caneta, pontos);
                return;
            }
            if (abre < 0.14f)
            {
                using (var caneta = Redonda(p.Olhos, 9)) g.DrawArc(caneta, x - w / 2, y - 12, w, 22, 15, 150);
                return;
            }
            var olho = new RectangleF(x - w / 2, y - h * abre / 2, w, h * abre);
            var estado = g.Save();
            if (p.Palpebra > 0) g.SetClip(new RectangleF(x - w, y - h / 2 + h * p.Palpebra, w * 2, h), CombineMode.Intersect);
            using (var b = new SolidBrush(p.Olhos)) g.FillEllipse(b, olho);
            // cor escura some no preto do corpo: ganha um contorno claro
            if (p.Olhos.GetBrightness() < 0.25f) using (var caneta = new Pen(Color.FromArgb(215, 205, 235), 4)) g.DrawEllipse(caneta, olho);
            g.Restore(estado);
        }

        static void Pata(Graphics g, float cx, float sobe)
        {
            if (sobe <= 0.01f) return;
            float w = 66, topo = 256 - 104 * sobe;
            var estado = g.Save();
            g.SetClip(new RectangleF(0, 0, 256, 255), CombineMode.Intersect);
            using (var p = new GraphicsPath())
            {
                p.AddArc(cx - w / 2, topo, w, w, 180, 180);
                p.AddLine(cx + w / 2, topo + w / 2, cx + w / 2, 300);
                p.AddLine(cx - w / 2, 300, cx - w / 2, topo + w / 2);
                p.CloseFigure();
                using (var b = new SolidBrush(Color.FromArgb(44, 34, 66))) g.FillPath(b, p);
                using (var c = new Pen(Color.FromArgb(178, 142, 255), 5)) g.DrawPath(c, p);
            }
            using (var c = Redonda(Color.FromArgb(178, 142, 255), 5))
                foreach (int dx in new[] { -11, 11 }) g.DrawLine(c, cx + dx, topo + 12, cx + dx, topo + 28);
            g.Restore(estado);
        }

        static void Sono(Graphics g, float t)
        {
            for (int k = 0; k < 2; k++)
            {
                float f = (t + k * 0.5f) % 1, s = 16 + 16 * f, x = 150 + 50 * f, y = 62 - 42 * f;
                int alfa = (int)(255 * Math.Min(1, Math.Sin(f * Math.PI) * 1.6));
                using (var c = Redonda(Color.FromArgb(alfa, 74, 44, 140), 7))
                    g.DrawLines(c, new[] { new PointF(x, y), new PointF(x + s, y), new PointF(x, y + s), new PointF(x + s, y + s) });
            }
        }

        static Pen Redonda(Color c, float largura)
        {
            return new Pen(c, largura) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        }
    }
}
