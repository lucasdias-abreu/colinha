// Desenha SVG com o GDI+ do Windows. Cobre o que Figma e Illustrator exportam: formas, traços,
// degradês, recortes, máscaras (como recorte), símbolos, imagens embutidas e texto simples.
// Não faz sombras nem desfoques. Nunca busca nada fora do próprio texto.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace Colinha
{
    public class Svg
    {
        static readonly Regex Comeco = new Regex(@"\A\s*(<\?xml[^>]*\?>\s*)?(<!--.*?-->\s*)*(<!DOCTYPE[^>]*>\s*)?<svg[\s>]", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        static readonly Regex Numero = new Regex(@"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?");
        static readonly HashSet<string> Herda = new HashSet<string> {
            "fill", "stroke", "stroke-width", "fill-rule", "clip-rule", "fill-opacity", "stroke-opacity", "stroke-linecap", "stroke-linejoin",
            "stroke-miterlimit", "stroke-dasharray", "color", "visibility", "font-size", "font-family", "font-weight", "font-style", "text-anchor" };
        static readonly HashSet<string> NaoDesenha = new HashSet<string> {
            "defs", "clipPath", "mask", "symbol", "linearGradient", "radialGradient", "pattern", "filter", "style", "title", "desc", "metadata", "marker", "script" };

        class Estilo : Dictionary<string, string>
        {
            public float Opacidade = 1;
            public string Ver(string nome, string padrao) { string v; return TryGetValue(nome, out v) ? v : padrao; }
        }

        readonly XmlElement raiz;
        readonly Dictionary<string, XmlElement> ids = new Dictionary<string, XmlElement>();
        readonly List<KeyValuePair<string, string>> css = new List<KeyValuePair<string, string>>();
        RectangleF caixa;
        float ampliacao = 1;  // pontos da tela por unidade do desenho
        int restam = 20000;  // limite de elementos, contra arquivos feitos para travar

        public static bool Parece(string t)
        {
            return t.Length > 11 && t.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0
                && t.TrimEnd().EndsWith("</svg>", StringComparison.OrdinalIgnoreCase) && Comeco.IsMatch(t);
        }

        // "24 x 24", ou "" se o arquivo não disser
        public static string Medidas(string t)
        {
            int i = t.IndexOf("<svg", StringComparison.OrdinalIgnoreCase), f = i < 0 ? -1 : t.IndexOf('>', i);
            if (f < 0) return "";
            string tag = t.Substring(i, f - i);
            var l = Regex.Match(tag, @"\swidth=[""']([\d.]+)(px)?[""']");
            var a = Regex.Match(tag, @"\sheight=[""']([\d.]+)(px)?[""']");
            if (l.Success && a.Success) return l.Groups[1].Value + " x " + a.Groups[1].Value;
            var v = Regex.Match(tag, @"viewBox=[""']\s*\S+[\s,]+\S+[\s,]+([\d.]+)[\s,]+([\d.]+)");
            return v.Success ? v.Groups[1].Value + " x " + v.Groups[2].Value : "";
        }

        // Devolve null se não der para desenhar; aí a tela mostra o código.
        public static Bitmap Desenhar(string texto, int maxL, int maxA)
        {
            try { return new Svg(texto).Pintar(maxL, maxA); }
            catch (Exception) { return null; }  // SVG quebrado faz o GDI+ lançar quase qualquer coisa
        }

        Svg(string texto)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var r = XmlReader.Create(new StringReader(texto.Trim()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
                doc.Load(r);
            raiz = doc.DocumentElement;
            foreach (var e in doc.GetElementsByTagName("*").OfType<XmlElement>())
            {
                string id = e.GetAttribute("id");
                if (id != "" && !ids.ContainsKey(id)) ids[id] = e;
                if (e.LocalName == "style")
                    foreach (Match m in Regex.Matches(Regex.Replace(e.InnerText, @"/\*.*?\*/", "", RegexOptions.Singleline), @"([^{}]+)\{([^{}]*)\}"))
                        foreach (var s in m.Groups[1].Value.Split(',')) css.Add(new KeyValuePair<string, string>(s.Trim(), m.Groups[2].Value));
            }
            var v = Numeros(raiz.GetAttribute("viewBox"));
            float l = Medida(raiz, "width", 0, 0), a = Medida(raiz, "height", 0, 0);
            caixa = v.Length == 4 ? new RectangleF(v[0], v[1], v[2], v[3]) : new RectangleF(0, 0, l > 0 ? l : 300, a > 0 ? a : 150);
        }

        Bitmap Pintar(int maxL, int maxA)
        {
            if (caixa.Width <= 0 || caixa.Height <= 0) return null;
            float f = Math.Min(maxL / caixa.Width, maxA / caixa.Height);
            int l = Math.Max(1, (int)(caixa.Width * f)), a = Math.Max(1, (int)(caixa.Height * f));
            ampliacao = f * 2;
            using (var dobro = new Bitmap(l * 2, a * 2, PixelFormat.Format32bppArgb))  // recorte do GDI+ é serrilhado: desenha em dobro e reduz
            {
                using (var g = Graphics.FromImage(dobro))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.ScaleTransform(l * 2 / caixa.Width, a * 2 / caixa.Height);
                    g.TranslateTransform(-caixa.X, -caixa.Y);
                    Elemento(g, raiz, new Estilo(), 0);
                }
                var r = new Bitmap(l, a, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(r)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(dobro, new Rectangle(0, 0, l, a)); }
                return r;
            }
        }

        // Fundo que contrasta com o desenho: um ícone preto some no tema escuro.
        public static bool PedeFundoClaro(Bitmap b)
        {
            double luz = 0, peso = 0;
            int passo = Math.Max(1, Math.Max(b.Width, b.Height) / 48);
            for (int y = 0; y < b.Height; y += passo)
                for (int x = 0; x < b.Width; x += passo)
                {
                    var c = b.GetPixel(x, y);
                    luz += c.A * (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
                    peso += c.A;
                }
            return peso > 0 && luz / peso < 0.45;
        }

        // ---------- estilo ----------
        Estilo Estilar(XmlElement e, Estilo pai)
        {
            var s = new Estilo { Opacidade = pai.Opacidade };
            foreach (var p in pai) if (Herda.Contains(p.Key)) s[p.Key] = p.Value;
            foreach (XmlAttribute a in e.Attributes) if (a.Name != "style" && a.Value != "inherit") s[a.Name] = a.Value.Trim();
            string classes = " " + e.GetAttribute("class") + " ", id = "#" + e.GetAttribute("id");
            foreach (var regra in css)
                if (regra.Key == e.LocalName || regra.Key == id || (regra.Key.StartsWith(".") && classes.Contains(" " + regra.Key.Substring(1) + " "))) Declarar(s, regra.Value);
            Declarar(s, e.GetAttribute("style"));
            s.Opacidade *= Fracao(s.Ver("opacity", "1"));
            return s;
        }

        static void Declarar(Estilo s, string texto)
        {
            foreach (var d in Regex.Split(texto, @";(?![^(]*\))"))
            {
                int i = d.IndexOf(':');
                if (i > 0) s[d.Substring(0, i).Trim()] = d.Substring(i + 1).Replace("!important", "").Trim();
            }
        }

        static float Fracao(string t)
        {
            var n = Numeros(t);
            return n.Length == 0 ? 1 : Math.Max(0, Math.Min(1, t.Contains("%") ? n[0] / 100 : n[0]));
        }

        static float[] Numeros(string t)
        {
            return Numero.Matches(t).Cast<Match>().Select(m => float.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        }

        static float Medida(XmlElement e, string nome, float padrao, float total)
        {
            string t = e.GetAttribute(nome);
            var n = Numeros(t);
            return n.Length == 0 ? padrao : t.Contains("%") ? n[0] / 100 * total : n[0];
        }

        XmlElement Alvo(string url)
        {
            var m = Regex.Match(url ?? "", @"^(?:url\(\s*[""']?)?#([^""')]+)");
            XmlElement e;
            return m.Success && ids.TryGetValue(m.Groups[1].Value, out e) ? e : null;
        }

        static string Ligacao(XmlElement e)
        {
            string h = e.GetAttribute("href");
            return h != "" ? h : e.GetAttribute("href", "http://www.w3.org/1999/xlink");
        }

        static Color? Cor(string t, string atual, float opacidade)
        {
            var v = Regex.Match(t, @"^var\([^,]*,(.*)\)$");  // o Figma às vezes exporta var(--fill-0, black)
            if (v.Success) t = v.Groups[1].Value.Trim();
            else if (t.StartsWith("var(")) t = "currentColor";
            if (t.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) t = atual;
            if (t == "none" || t == "transparent" || t == "") return null;
            Color c;
            if (!Classificador.TentarCor(t, out c))
            {
                c = Color.FromName(t);
                if (!c.IsKnownColor) c = Color.Black;
            }
            var alfa = Regex.Match(t, @"^(?:rgb|hsl)a?\(.*[,/]\s*([\d.]+%?)\s*\)$");
            float a = c.A / 255f;
            if (alfa.Success && (t.Contains("/") || t.Split(',').Length == 4)) a = Fracao(alfa.Groups[1].Value);
            return Color.FromArgb((int)(255 * a * opacidade), c);
        }

        static Matrix Transformacao(string t)
        {
            var r = new Matrix();
            foreach (Match m in Regex.Matches(t ?? "", @"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)"))
            {
                var n = Numeros(m.Groups[2].Value);
                if (n.Length == 0) continue;
                float seg = n.Length > 1 ? n[1] : 0;
                switch (m.Groups[1].Value)
                {
                    case "matrix": if (n.Length == 6) using (var x = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5])) r.Multiply(x); break;
                    case "translate": r.Translate(n[0], seg); break;
                    case "scale": r.Scale(n[0], n.Length > 1 ? n[1] : n[0]); break;
                    case "rotate": if (n.Length == 3) r.RotateAt(n[0], new PointF(n[1], n[2])); else r.Rotate(n[0]); break;
                    case "skewX": r.Shear((float)Math.Tan(n[0] * Math.PI / 180), 0); break;
                    case "skewY": r.Shear(0, (float)Math.Tan(n[0] * Math.PI / 180)); break;
                }
            }
            return r;
        }

        // ---------- árvore ----------
        void Elemento(Graphics g, XmlElement e, Estilo pai, int nivel)
        {
            if (nivel > 60 || --restam < 0 || NaoDesenha.Contains(e.LocalName)) return;
            var s = Estilar(e, pai);
            if (s.Ver("display", "") == "none") return;
            var antes = g.Save();
            using (var m = Transformacao(s.Ver("transform", "")))
            {
                if (!m.IsInvertible) { g.Restore(antes); return; }  // achatado até sumir
                g.MultiplyTransform(m);
            }
            foreach (var nome in new[] { "clip-path", "mask" })
            {
                var alvo = Alvo(s.Ver(nome, null));
                if (alvo == null) continue;
                using (var recorte = new GraphicsPath())
                {
                    using (var m = new Matrix()) Juntar(recorte, alvo, s, m, 0);
                    if (alvo.GetAttribute(nome == "mask" ? "maskContentUnits" : "clipPathUnits") == "objectBoundingBox") continue;
                    if (recorte.PointCount > 0) g.SetClip(recorte, CombineMode.Intersect);
                }
            }
            bool visivel = s.Ver("visibility", "") != "hidden";
            if (e.LocalName == "use")
            {
                var alvo = Alvo(Ligacao(e));
                g.TranslateTransform(Medida(e, "x", 0, caixa.Width), Medida(e, "y", 0, caixa.Height));
                if (alvo != null && alvo.LocalName == "symbol") Simbolo(g, alvo, e, s, nivel);
                else if (alvo != null) Elemento(g, alvo, s, nivel + 1);
            }
            else if (e.LocalName == "image") { if (visivel) Imagem(g, e); }
            else if (e.LocalName == "text") { if (visivel) using (var p = Texto(e, s)) Forma(g, p, s); }
            else
            {
                using (var p = Geometria(e)) if (p != null && visivel) Forma(g, p, s);
                if (e.LocalName == "svg" && nivel > 0) g.TranslateTransform(Medida(e, "x", 0, caixa.Width), Medida(e, "y", 0, caixa.Height));
                foreach (var filho in e.ChildNodes.OfType<XmlElement>()) Elemento(g, filho, s, nivel + 1);
            }
            g.Restore(antes);
        }

        void Simbolo(Graphics g, XmlElement simbolo, XmlElement uso, Estilo s, int nivel)
        {
            var v = Numeros(simbolo.GetAttribute("viewBox"));
            if (v.Length == 4 && v[2] > 0 && v[3] > 0)
            {
                float f = Math.Min(Medida(uso, "width", v[2], caixa.Width) / v[2], Medida(uso, "height", v[3], caixa.Height) / v[3]);
                g.ScaleTransform(f, f);
                g.TranslateTransform(-v[0], -v[1]);
            }
            var dentro = Estilar(simbolo, s);
            foreach (var filho in simbolo.ChildNodes.OfType<XmlElement>()) Elemento(g, filho, dentro, nivel + 1);
        }

        // Soma as formas de um clipPath ou mask em um só contorno.
        void Juntar(GraphicsPath tudo, XmlElement e, Estilo pai, Matrix m, int nivel)
        {
            if (nivel > 20 || --restam < 0) return;
            foreach (var filho in e.ChildNodes.OfType<XmlElement>())
            {
                var s = Estilar(filho, pai);
                using (var aqui = m.Clone())
                {
                    using (var t = Transformacao(s.Ver("transform", ""))) aqui.Multiply(t);
                    if (filho.LocalName == "use")
                    {
                        aqui.Translate(Medida(filho, "x", 0, 0), Medida(filho, "y", 0, 0));
                        var alvo = Alvo(Ligacao(filho));
                        using (var p = alvo == null ? null : Geometria(alvo)) Somar(tudo, p, aqui, s);
                    }
                    else
                    {
                        using (var p = Geometria(filho)) Somar(tudo, p, aqui, s);
                        if (filho.LocalName == "g") Juntar(tudo, filho, s, aqui, nivel + 1);
                    }
                }
            }
        }

        static void Somar(GraphicsPath tudo, GraphicsPath p, Matrix m, Estilo s)
        {
            if (p == null || p.PointCount == 0) return;
            p.Transform(m);
            tudo.FillMode = s.Ver("clip-rule", s.Ver("fill-rule", "")) == "evenodd" ? FillMode.Alternate : FillMode.Winding;
            tudo.AddPath(p, false);
        }

        // ---------- pintura ----------
        void Forma(Graphics g, GraphicsPath p, Estilo s)
        {
            if (p.PointCount == 0) return;
            p.FillMode = s.Ver("fill-rule", "") == "evenodd" ? FillMode.Alternate : FillMode.Winding;
            var limites = p.GetBounds();
            Preencher(g, p, limites, s);
            var n = Numeros(s.Ver("stroke-width", "1"));
            float largura = n.Length > 0 ? n[0] : 1;
            if (largura <= 0 || s.Ver("stroke", "none") == "none") return;
            using (var b = Pincel(s.Ver("stroke", "none"), s, "stroke-opacity", RectangleF.Inflate(limites, largura, largura)))
            {
                if (b == null) return;
                using (var c = new Pen(b, largura))
                {
                    string ponta = s.Ver("stroke-linecap", ""), junta = s.Ver("stroke-linejoin", "");
                    c.StartCap = c.EndCap = ponta == "round" ? LineCap.Round : ponta == "square" ? LineCap.Square : LineCap.Flat;
                    c.LineJoin = junta == "round" ? LineJoin.Round : junta == "bevel" ? LineJoin.Bevel : LineJoin.MiterClipped;
                    c.MiterLimit = Math.Max(1, Numeros(s.Ver("stroke-miterlimit", "4")).FirstOrDefault());
                    var traco = Numeros(s.Ver("stroke-dasharray", ""));
                    if (traco.Length > 0 && traco.All(x => x >= 0) && traco.Sum() > 0)
                    {
                        if (traco.Length % 2 == 1) traco = traco.Concat(traco).ToArray();
                        c.DashPattern = traco.Select(x => Math.Max(0.001f, x / largura)).ToArray();
                        if (ponta == "round") c.DashCap = DashCap.Round;
                    }
                    g.DrawPath(c, p);
                }
            }
        }

        void Preencher(Graphics g, GraphicsPath p, RectangleF limites, Estilo s)
        {
            string cor = s.Ver("fill", "black");
            var alvo = Alvo(cor);
            if (alvo != null && alvo.LocalName == "pattern")  // imagens do Figma vêm assim
            {
                var antes = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                if (alvo.GetAttribute("patternUnits") != "userSpaceOnUse") g.TranslateTransform(limites.X, limites.Y);
                if (alvo.GetAttribute("patternContentUnits") == "objectBoundingBox") g.ScaleTransform(Math.Max(limites.Width, 1e-4f), Math.Max(limites.Height, 1e-4f));
                foreach (var filho in alvo.ChildNodes.OfType<XmlElement>()) Elemento(g, filho, new Estilo { Opacidade = s.Opacidade }, 30);
                g.Restore(antes);
                return;
            }
            using (var b = Pincel(cor, s, "fill-opacity", limites)) if (b != null) g.FillPath(b, p);
        }

        Brush Pincel(string cor, Estilo s, string opacidade, RectangleF limites)
        {
            float o = s.Opacidade * Fracao(s.Ver(opacidade, "1"));
            string atual = s.Ver("color", "black");
            if (cor.StartsWith("url("))
            {
                var alvo = Alvo(cor);
                if (alvo != null && alvo.LocalName.EndsWith("Gradient")) return Degrade(alvo, limites, o, atual);
                int fim = cor.IndexOf(')');
                cor = fim + 1 < cor.Length ? cor.Substring(fim + 1).Trim() : "none";
            }
            var c = Cor(cor, atual, o);
            return c == null ? null : new SolidBrush(c.Value);
        }

        string DoDegrade(XmlElement e, string nome, string padrao)
        {
            for (int k = 0; k < 8 && e != null; k++)
            {
                if (e.HasAttribute(nome)) return e.GetAttribute(nome);
                e = Alvo(Ligacao(e));
            }
            return padrao;
        }

        static float Coordenada(string t, float total) { var n = Numeros(t); return n.Length == 0 ? 0 : t.Contains("%") ? n[0] / 100 * total : n[0]; }

        Brush Degrade(XmlElement e, RectangleF limites, float opacidade, string atual)
        {
            var dono = e;
            for (int k = 0; k < 8 && !dono.ChildNodes.OfType<XmlElement>().Any(x => x.LocalName == "stop"); k++)
            {
                var outro = Alvo(Ligacao(dono));
                if (outro == null) return null;
                dono = outro;
            }
            var paradas = new List<KeyValuePair<float, Color>>();
            foreach (var p in dono.ChildNodes.OfType<XmlElement>().Where(x => x.LocalName == "stop"))
            {
                var s = Estilar(p, new Estilo());
                float t = Fracao(s.Ver("offset", "0"));
                if (paradas.Count > 0) t = Math.Max(t, paradas.Last().Key);
                float a = opacidade * Fracao(s.Ver("stop-opacity", "1"));
                paradas.Add(new KeyValuePair<float, Color>(t, Cor(s.Ver("stop-color", "black"), atual, a) ?? Color.Transparent));
            }
            if (paradas.Count == 0) return null;
            if (paradas.Count == 1 || limites.Width <= 0 && limites.Height <= 0) return new SolidBrush(paradas.Last().Value);

            bool relativo = DoDegrade(e, "gradientUnits", "") != "userSpaceOnUse", linear = e.LocalName == "linearGradient";
            float w = relativo ? 1 : caixa.Width, h = relativo ? 1 : caixa.Height;
            PointF a0, foco = PointF.Empty;
            float ux, uy, raio = 1;
            if (linear)
            {
                a0 = new PointF(Coordenada(DoDegrade(e, "x1", "0"), w), Coordenada(DoDegrade(e, "y1", "0"), h));
                ux = Coordenada(DoDegrade(e, "x2", "100%"), w) - a0.X;
                uy = Coordenada(DoDegrade(e, "y2", "0"), h) - a0.Y;
                float q = ux * ux + uy * uy;
                if (q < 1e-12f) return new SolidBrush(paradas.Last().Value);
                ux /= q; uy /= q;
            }
            else
            {
                string cx = DoDegrade(e, "cx", "50%"), cy = DoDegrade(e, "cy", "50%");
                a0 = new PointF(Coordenada(cx, w), Coordenada(cy, h));
                raio = Coordenada(DoDegrade(e, "r", "50%"), relativo ? 1 : (float)Math.Sqrt((w * w + h * h) / 2));
                if (raio <= 0) return new SolidBrush(paradas.Last().Value);
                ux = uy = 0;
                foco = new PointF((Coordenada(DoDegrade(e, "fx", cx), w) - a0.X) / raio, (Coordenada(DoDegrade(e, "fy", cy), h) - a0.Y) / raio);
                float longe = (float)Math.Sqrt(foco.X * foco.X + foco.Y * foco.Y);
                if (longe > 0.99f) foco = new PointF(foco.X / longe * 0.99f, foco.Y / longe * 0.99f);
            }

            // Tabela com as cores de 0 a 1, e uma textura calculada ponto a ponto sobre a área da forma.
            // O GDI+ não faz degradê circular com transparência e várias cores de forma confiável.
            var cores = new int[1025];
            for (int k = 0, p = 0; k <= 1024; k++)
            {
                float t = k / 1024f;
                while (p < paradas.Count && paradas[p].Key <= t) p++;
                if (p == 0) cores[k] = paradas[0].Value.ToArgb();
                else if (p == paradas.Count) cores[k] = paradas[p - 1].Value.ToArgb();
                else
                {
                    Color c0 = paradas[p - 1].Value, c1 = paradas[p].Value;
                    float f = (t - paradas[p - 1].Key) / (paradas[p].Key - paradas[p - 1].Key);
                    cores[k] = Color.FromArgb((int)(c0.A + (c1.A - c0.A) * f), (int)(c0.R + (c1.R - c0.R) * f), (int)(c0.G + (c1.G - c0.G) * f), (int)(c0.B + (c1.B - c0.B) * f)).ToArgb();
                }
            }
            string espalha = DoDegrade(e, "spreadMethod", "pad");
            var area = RectangleF.Inflate(limites, limites.Width * 0.02f + 1e-3f, limites.Height * 0.02f + 1e-3f);
            int nx = Math.Max(8, Math.Min(256, (int)(area.Width * ampliacao))), ny = Math.Max(8, Math.Min(256, (int)(area.Height * ampliacao)));
            using (var m = new Matrix())
            {
                if (relativo) { m.Translate(limites.X, limites.Y); m.Scale(Math.Max(limites.Width, 1e-3f), Math.Max(limites.Height, 1e-3f)); }
                using (var t = Transformacao(DoDegrade(e, "gradientTransform", ""))) m.Multiply(t);
                if (!m.IsInvertible) return new SolidBrush(paradas.Last().Value);
                m.Invert();
                var v = m.Elements;
                var pontos = new int[nx * ny];
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        float x = area.X + (i + 0.5f) / nx * area.Width, y = area.Y + (j + 0.5f) / ny * area.Height;
                        float gx = v[0] * x + v[2] * y + v[4] - a0.X, gy = v[1] * x + v[3] * y + v[5] - a0.Y;
                        double t;
                        if (linear) t = gx * ux + gy * uy;
                        else
                        {
                            double dx = gx / raio - foco.X, dy = gy / raio - foco.Y, a = dx * dx + dy * dy, b = foco.X * dx + foco.Y * dy;
                            double c = 1 - foco.X * foco.X - foco.Y * foco.Y;
                            t = a < 1e-12 ? 0 : a / (-b + Math.Sqrt(b * b + a * c));
                        }
                        if (espalha == "repeat") t -= Math.Floor(t);
                        else if (espalha == "reflect") { t = Math.Abs(t) % 2; if (t > 1) t = 2 - t; }
                        pontos[j * nx + i] = cores[(int)(Math.Max(0, Math.Min(1, t)) * 1024)];
                    }
                using (var textura = new Bitmap(nx, ny, PixelFormat.Format32bppArgb))
                {
                    var trava = textura.LockBits(new Rectangle(0, 0, nx, ny), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    System.Runtime.InteropServices.Marshal.Copy(pontos, 0, trava.Scan0, pontos.Length);
                    textura.UnlockBits(trava);
                    var pincel = new TextureBrush(textura, WrapMode.TileFlipXY);
                    using (var lugar = new Matrix(area.Width / nx, 0, 0, area.Height / ny, area.X, area.Y)) pincel.Transform = lugar;
                    return pincel;
                }
            }
        }

        void Imagem(Graphics g, XmlElement e)
        {
            var m = Regex.Match(Ligacao(e), @"^data:image/(png|jpe?g|gif|bmp);base64,", RegexOptions.IgnoreCase);
            if (!m.Success) return;  // nada de buscar imagem de fora
            using (var ms = new MemoryStream(Convert.FromBase64String(Ligacao(e).Substring(m.Length))))
            using (var img = Image.FromStream(ms))
            {
                float w = Medida(e, "width", img.Width, caixa.Width), h = Medida(e, "height", img.Height, caixa.Height);
                float x = Medida(e, "x", 0, caixa.Width), y = Medida(e, "y", 0, caixa.Height);
                if (e.GetAttribute("preserveAspectRatio") != "none")
                {
                    float f = Math.Min(w / img.Width, h / img.Height);
                    x += (w - img.Width * f) / 2; y += (h - img.Height * f) / 2;
                    w = img.Width * f; h = img.Height * f;
                }
                g.DrawImage(img, new RectangleF(x, y, w, h), new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel);
            }
        }

        GraphicsPath Texto(XmlElement e, Estilo s)
        {
            var p = new GraphicsPath();
            var lugar = new PointF(Medida(e, "x", 0, caixa.Width), Medida(e, "y", 0, caixa.Height));
            Escrever(p, e, s, ref lugar);
            return p;
        }

        void Escrever(GraphicsPath p, XmlElement e, Estilo s, ref PointF lugar)
        {
            foreach (XmlNode n in e.ChildNodes)
            {
                var filho = n as XmlElement;
                if (filho != null && filho.LocalName == "tspan")
                {
                    lugar = new PointF(Medida(filho, "x", lugar.X, caixa.Width) + Medida(filho, "dx", 0, 0), Medida(filho, "y", lugar.Y, caixa.Height) + Medida(filho, "dy", 0, 0));
                    Escrever(p, filho, Estilar(filho, s), ref lugar);
                }
                else if (n is XmlText)
                {
                    string t = Regex.Replace(n.Value, @"\s+", " ");
                    if (t.Trim() == "") continue;
                    float tam = Math.Max(0.1f, Numeros(s.Ver("font-size", "16")).DefaultIfEmpty(16).First());
                    string peso = s.Ver("font-weight", "");
                    var estilo = (peso == "bold" || peso == "600" || peso == "700" || peso == "800" || peso == "900" ? FontStyle.Bold : 0) | (s.Ver("font-style", "") == "italic" ? FontStyle.Italic : 0);
                    using (var f = Familia(s.Ver("font-family", "")))
                    using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
                    using (var linha = new GraphicsPath())
                    {
                        if (!f.IsStyleAvailable(estilo)) estilo = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic }.First(f.IsStyleAvailable);
                        linha.AddString(t, f, (int)estilo, tam, PointF.Empty, sf);
                        float w = linha.PointCount == 0 ? 0 : linha.GetBounds().Right, ancora = s.Ver("text-anchor", "") == "middle" ? w / 2 : s.Ver("text-anchor", "") == "end" ? w : 0;
                        using (var m = new Matrix(1, 0, 0, 1, lugar.X - ancora, lugar.Y - tam * f.GetCellAscent(estilo) / f.GetEmHeight(estilo))) linha.Transform(m);
                        if (linha.PointCount > 0) p.AddPath(linha, false);
                        lugar.X += w;
                    }
                }
            }
        }

        static FontFamily Familia(string nomes)
        {
            foreach (var nome in nomes.Split(','))
                try { if (nome.Trim(' ', '"', '\'') != "") return new FontFamily(nome.Trim(' ', '"', '\'')); } catch (ArgumentException) { }
            return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif);
        }

        // ---------- formas ----------
        GraphicsPath Geometria(XmlElement e)
        {
            Func<string, float, float> n = (nome, total) => Medida(e, nome, 0, total);
            float W = caixa.Width, H = caixa.Height;
            var p = new GraphicsPath();
            switch (e.LocalName)
            {
                case "path": new Caminho(p).Ler(e.GetAttribute("d")); return p;
                case "rect":
                    float x = n("x", W), y = n("y", H), w = n("width", W), h = n("height", H);
                    float rx = Medida(e, "rx", -1, W), ry = Medida(e, "ry", -1, H);
                    if (rx < 0) rx = Math.Max(0, ry);
                    if (ry < 0) ry = rx;
                    rx = Math.Min(rx, w / 2); ry = Math.Min(ry, h / 2);
                    if (w <= 0 || h <= 0) return p;
                    if (rx <= 0 || ry <= 0) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
                    p.AddArc(x, y, 2 * rx, 2 * ry, 180, 90);
                    p.AddArc(x + w - 2 * rx, y, 2 * rx, 2 * ry, 270, 90);
                    p.AddArc(x + w - 2 * rx, y + h - 2 * ry, 2 * rx, 2 * ry, 0, 90);
                    p.AddArc(x, y + h - 2 * ry, 2 * rx, 2 * ry, 90, 90);
                    p.CloseFigure();
                    return p;
                case "circle":
                case "ellipse":
                    float a = e.LocalName == "circle" ? n("r", W) : n("rx", W), b = e.LocalName == "circle" ? a : n("ry", H);
                    if (a > 0 && b > 0) p.AddEllipse(n("cx", W) - a, n("cy", H) - b, 2 * a, 2 * b);
                    return p;
                case "line": p.AddLine(n("x1", W), n("y1", H), n("x2", W), n("y2", H)); return p;
                case "polyline":
                case "polygon":
                    var v = Numeros(e.GetAttribute("points"));
                    var pontos = Enumerable.Range(0, v.Length / 2).Select(k => new PointF(v[2 * k], v[2 * k + 1])).ToArray();
                    if (pontos.Length > 1) p.AddLines(pontos);
                    if (pontos.Length > 1 && e.LocalName == "polygon") p.CloseFigure();
                    return p;
            }
            p.Dispose();
            return null;
        }

        // Atributo "d" de <path>.
        class Caminho
        {
            readonly GraphicsPath p;
            string d;
            int i;
            PointF aqui, comeco, controle;

            public Caminho(GraphicsPath p) { this.p = p; }

            void Pular() { while (i < d.Length && (d[i] == ',' || char.IsWhiteSpace(d[i]))) i++; }

            bool TemNumero() { Pular(); return i < d.Length && (char.IsDigit(d[i]) || d[i] == '-' || d[i] == '+' || d[i] == '.'); }

            float N()
            {
                Pular();
                var m = Numero.Match(d, i);
                if (!m.Success || m.Index != i) throw new FormatException();
                i += m.Length;
                return float.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            bool Bandeira()  // "0" ou "1", às vezes colados: a1 1 0 01.5.5
            {
                Pular();
                if (i >= d.Length || (d[i] != '0' && d[i] != '1')) throw new FormatException();
                return d[i++] == '1';
            }

            PointF P(bool rel) { float x = N(), y = N(); return rel ? new PointF(aqui.X + x, aqui.Y + y) : new PointF(x, y); }

            void Reta(PointF b) { p.AddLine(aqui, b); aqui = b; }
            void Curva(PointF a, PointF b, PointF c) { p.AddBezier(aqui, a, b, c); controle = b; aqui = c; }

            void Quadratica(PointF q, PointF c)
            {
                var a = new PointF(aqui.X + (q.X - aqui.X) * 2 / 3, aqui.Y + (q.Y - aqui.Y) * 2 / 3);
                var b = new PointF(c.X + (q.X - c.X) * 2 / 3, c.Y + (q.Y - c.Y) * 2 / 3);
                Curva(a, b, c);
                controle = q;
            }

            // Num trecho com erro, fica desenhado o que veio antes, como fazem os navegadores.
            public void Ler(string texto)
            {
                d = texto;
                try { Comandos(); } catch (FormatException) { }
            }

            void Comandos()
            {
                char antes = ' ';
                while (true)
                {
                    Pular();
                    if (i >= d.Length) return;
                    char c = d[i++];
                    if (char.IsLower(c) ? "mlhvcsqtaz".IndexOf(c) < 0 : "MLHVCSQTAZ".IndexOf(c) < 0) throw new FormatException();
                    bool rel = char.IsLower(c);
                    char k = char.ToUpperInvariant(c);
                    if (k == 'Z') { p.CloseFigure(); aqui = comeco; antes = k; continue; }
                    do
                    {
                        PointF espelho = new PointF(2 * aqui.X - controle.X, 2 * aqui.Y - controle.Y);
                        switch (k)
                        {
                            case 'M': aqui = comeco = P(rel); p.StartFigure(); antes = 'M'; k = 'L'; continue;
                            case 'L': Reta(P(rel)); break;
                            case 'H': float x = N(); Reta(new PointF(rel ? aqui.X + x : x, aqui.Y)); break;
                            case 'V': float y = N(); Reta(new PointF(aqui.X, rel ? aqui.Y + y : y)); break;
                            case 'C': { var a = P(rel); var b = P(rel); Curva(a, b, P(rel)); break; }
                            case 'S': { var a = antes == 'C' || antes == 'S' ? espelho : aqui; var b = P(rel); Curva(a, b, P(rel)); break; }
                            case 'Q': { var a = P(rel); Quadratica(a, P(rel)); break; }
                            case 'T': Quadratica(antes == 'Q' || antes == 'T' ? espelho : aqui, P(rel)); break;
                            case 'A': { float rx = N(), ry = N(), giro = N(); bool grande = Bandeira(), sentido = Bandeira(); Arco(rx, ry, giro, grande, sentido, P(rel)); break; }
                        }
                        antes = k;
                    } while (TemNumero());
                }
            }

            // Conversão do arco para curvas, conforme o apêndice B.2.4 da especificação do SVG 2.
            void Arco(float rx, float ry, float giro, bool grande, bool sentido, PointF fim)
            {
                double a = Math.Abs(rx), b = Math.Abs(ry), f = giro * Math.PI / 180, cos = Math.Cos(f), sen = Math.Sin(f);
                if (a < 1e-6 || b < 1e-6) { Reta(fim); return; }
                if (aqui == fim) return;
                double mx = (aqui.X - fim.X) / 2.0, my = (aqui.Y - fim.Y) / 2.0, x1 = cos * mx + sen * my, y1 = -sen * mx + cos * my;
                double sobra = x1 * x1 / (a * a) + y1 * y1 / (b * b);
                if (sobra > 1) { a *= Math.Sqrt(sobra); b *= Math.Sqrt(sobra); }
                double den = a * a * y1 * y1 + b * b * x1 * x1;
                double r = Math.Sqrt(Math.Max(0, (a * a * b * b - den) / den)) * (grande == sentido ? -1 : 1);
                double cx1 = r * a * y1 / b, cy1 = -r * b * x1 / a;
                double cx = cos * cx1 - sen * cy1 + (aqui.X + fim.X) / 2.0, cy = sen * cx1 + cos * cy1 + (aqui.Y + fim.Y) / 2.0;
                double t0 = Math.Atan2((y1 - cy1) / b, (x1 - cx1) / a), dt = Math.Atan2((-y1 - cy1) / b, (-x1 - cx1) / a) - t0;
                if (sentido && dt < 0) dt += 2 * Math.PI;
                if (!sentido && dt > 0) dt -= 2 * Math.PI;
                int partes = Math.Max(1, (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 2) - 1e-6));
                double passo = dt / partes, k = 4.0 / 3 * Math.Tan(passo / 4);
                Func<double, double, PointF> ponto = (u, v) => new PointF((float)(cx + cos * a * u - sen * b * v), (float)(cy + sen * a * u + cos * b * v));
                for (int n = 0; n < partes; n++)
                {
                    double s = t0 + n * passo, e = s + passo;
                    Curva(ponto(Math.Cos(s) - k * Math.Sin(s), Math.Sin(s) + k * Math.Cos(s)), ponto(Math.Cos(e) + k * Math.Sin(e), Math.Sin(e) - k * Math.Cos(e)),
                        n == partes - 1 ? fim : ponto(Math.Cos(e), Math.Sin(e)));
                }
            }
        }
    }
}
