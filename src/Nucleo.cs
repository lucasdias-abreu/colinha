// Classificação, limites e armazenamento do histórico. Não depende da janela.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Colinha
{
    public enum Tipo { Texto, Link, Imagem, Cor, Arquivo, Svg }  // só acrescente no fim: o número vai para o disco

    public class Item
    {
        public string Id;
        public Tipo Tipo;
        public string Texto = "";      // texto, link, cor, caminhos, ou "LxA" da imagem
        public DateTime Quando;
        public bool Fixado;
        public long Bytes;
        public string Origem = "";     // programa de onde veio
        public string Colecao = "";    // só itens fixados têm coleção
    }

    public static class Classificador
    {
        static readonly Regex Hex = new Regex(@"^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$", RegexOptions.IgnoreCase);
        static readonly Regex Rgb = new Regex(@"^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*(?:[,/]\s*([\d.]+%?)\s*)?\)$", RegexOptions.IgnoreCase);
        static readonly Regex Hsl = new Regex(@"^hsla?\(\s*([\d.]+)(?:deg)?\s*[, ]\s*([\d.]+)%\s*[, ]\s*([\d.]+)%\s*(?:[,/]\s*[\d.]+%?\s*)?\)$", RegexOptions.IgnoreCase);
        static readonly Regex Url = new Regex(@"^(https?://|www\.)[^\s]+$", RegexOptions.IgnoreCase);

        public static Tipo DeTexto(string t)
        {
            Color c;
            string s = t.Trim();
            if (TentarCor(s, out c)) return Tipo.Cor;
            if (Url.IsMatch(s)) return Tipo.Link;
            if (Svg.Parece(s)) return Tipo.Svg;
            return Tipo.Texto;
        }

        public static bool TentarCor(string s, out Color cor)
        {
            cor = Color.Empty;
            s = s.Trim().TrimEnd(';');
            if (s.Length > 60) return false;
            Match m = Hex.Match(s);
            if (m.Success)
            {
                string h = m.Groups[1].Value;
                if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
                int a = h.Length == 8 ? Convert.ToInt32(h.Substring(6, 2), 16) : 255;
                cor = Color.FromArgb(a, Convert.ToInt32(h.Substring(0, 2), 16),
                    Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16));
                return true;
            }
            m = Rgb.Match(s);
            if (m.Success)
            {
                int r = int.Parse(m.Groups[1].Value), g = int.Parse(m.Groups[2].Value), b = int.Parse(m.Groups[3].Value);
                if (r > 255 || g > 255 || b > 255) return false;
                cor = Color.FromArgb(r, g, b);
                return true;
            }
            m = Hsl.Match(s);
            if (m.Success)
            {
                double h, sat, l;
                var inv = CultureInfo.InvariantCulture;
                if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, inv, out h) ||
                    !double.TryParse(m.Groups[2].Value, NumberStyles.Float, inv, out sat) ||
                    !double.TryParse(m.Groups[3].Value, NumberStyles.Float, inv, out l) || sat > 100 || l > 100) return false;
                sat /= 100; l /= 100; h %= 360;
                double a = sat * Math.Min(l, 1 - l);
                Func<double, int> f = n => { double k = (n + h / 30) % 12; return (int)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); };
                cor = Color.FromArgb(f(0), f(8), f(4));
                return true;
            }
            return false;
        }
    }

    // Transformações de texto. Devolvem null quando não se aplicam.
    public static class Transformar
    {
        public static string Maiusculas(string t) { return t.ToUpper(); }
        public static string Minusculas(string t) { return t.ToLower(); }
        public static string Titulo(string t) { return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(t.ToLower()); }

        public static string SemEspacos(string t)
        {
            t = t.Replace("\r\n", "\n").Replace('\r', '\n');
            t = Regex.Replace(t, @"[ \t\u00a0]+", " ");
            t = Regex.Replace(t, @" ?\n ?", "\n");
            return Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
        }

        public static string UmaLinha(string t) { return Regex.Replace(t, @"\s+", " ").Trim(); }

        // Reescreve o JSON com recuo, sem mexer em números nem textos.
        public static string Json(string t)
        {
            var sb = new StringBuilder();
            int i = 0;
            if (!Valor(t, ref i, sb, 0)) return null;
            Pular(t, ref i);
            return i == t.Length ? sb.ToString() : null;
        }

        static void Pular(string t, ref int i) { while (i < t.Length && " \t\r\n".IndexOf(t[i]) >= 0) i++; }

        static readonly Regex Solto = new Regex(@"\G(true|false|null|-?(0|[1-9]\d*)(\.\d+)?([eE][+-]?\d+)?)");
        static readonly Regex Aspas = new Regex(@"\G""([^""\\\x00-\x1f]|\\([""\\/bfnrt]|u[0-9a-fA-F]{4}))*""");

        static bool Ler(Regex r, string t, ref int i, StringBuilder sb)
        {
            var m = r.Match(t, i);
            if (!m.Success) return false;
            sb.Append(m.Value);
            i += m.Length;
            return true;
        }

        static bool Valor(string t, ref int i, StringBuilder sb, int nivel)
        {
            Pular(t, ref i);
            if (i >= t.Length || nivel > 200) return false;
            char abre = t[i];
            if (abre == '"') return Ler(Aspas, t, ref i, sb);
            if (abre != '{' && abre != '[') return Ler(Solto, t, ref i, sb);
            char fecha = abre == '{' ? '}' : ']';
            sb.Append(abre);
            i++;
            Pular(t, ref i);
            if (i < t.Length && t[i] == fecha) { sb.Append(fecha); i++; return true; }
            while (true)
            {
                sb.Append("\r\n").Append(' ', (nivel + 1) * 2);
                Pular(t, ref i);
                if (abre == '{')
                {
                    if (!Ler(Aspas, t, ref i, sb)) return false;
                    Pular(t, ref i);
                    if (i >= t.Length || t[i++] != ':') return false;
                    sb.Append(": ");
                }
                if (!Valor(t, ref i, sb, nivel + 1)) return false;
                Pular(t, ref i);
                if (i >= t.Length) return false;
                char x = t[i++];
                if (x == fecha) { sb.Append("\r\n").Append(' ', nivel * 2).Append(fecha); return true; }
                if (x != ',') return false;
                sb.Append(',');
            }
        }
    }

    public class Historico
    {
        public const int MaxItens = 1000;
        public const int DiasGuardados = 30;
        public const long MaxBytesTotal = 50L * 1024 * 1024;
        public const long MaxBytesImagem = 8L * 1024 * 1024;
        public const int MaxCaracteres = 100000;
        public const int MaxCaracteresSvg = 2000000;  // pode trazer imagens embutidas
        public const long MaxBytesTexto = 10L * 1024 * 1024;  // o texto fica na memória

        public static readonly string[] ColecoesPadrao = { "Trabalho", "Pessoal", "Código" };

        public readonly List<Item> Itens = new List<Item>();  // mais recente primeiro
        readonly string pasta;                               // null = só na memória (demonstração)
        readonly Dictionary<string, byte[]> memoria = new Dictionary<string, byte[]>();

        public Historico(string pasta)
        {
            this.pasta = pasta;
            if (pasta == null) return;
            Directory.CreateDirectory(pasta);
            Carregar();
            Limpar();
        }

        static string Hash(Tipo t, byte[] dados)
        {
            using (var sha = SHA1.Create())
                return ((int)t) + "-" + BitConverter.ToString(sha.ComputeHash(dados)).Replace("-", "");
        }

        public bool AdicionarTexto(string texto, Tipo tipo, string origem = "")
        {
            if (string.IsNullOrWhiteSpace(texto) || texto.Length > (tipo == Tipo.Svg ? MaxCaracteresSvg : MaxCaracteres)) return false;
            byte[] d = Encoding.UTF8.GetBytes(texto);
            Inserir(new Item { Id = Hash(tipo, d), Tipo = tipo, Texto = texto, Bytes = d.Length, Origem = origem });
            return true;
        }

        public bool AdicionarImagem(byte[] png, int largura, int altura, string origem = "")
        {
            string id = Hash(Tipo.Imagem, png);
            byte[] dados = Encolher(png);
            if (dados.Length > MaxBytesImagem) return false;
            var item = new Item { Id = id, Tipo = Tipo.Imagem, Texto = largura + " x " + altura, Bytes = dados.Length, Origem = origem };
            if (pasta == null) memoria[item.Id] = dados; else Gravar(Arquivo(item.Id), dados);
            Inserir(item);
            return true;
        }

        public byte[] Imagem(Item i)
        {
            if (pasta == null) return memoria.ContainsKey(i.Id) ? memoria[i.Id] : null;
            return Ler(Arquivo(i.Id));
        }

        // Fotos viram JPEG quando isso corta o tamanho pela metade ou mais.
        // Capturas de tela costumam continuar em PNG, e imagens com transparência sempre.
        public static byte[] Encolher(byte[] png)
        {
            if (png.Length < 150 * 1024) return png;
            try
            {
                using (var img = new Bitmap(new MemoryStream(png)))
                {
                    if (TemTransparencia(img)) return png;
                    var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    using (var p = new EncoderParameters(1))
                    using (var ms = new MemoryStream())
                    {
                        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
                        img.Save(ms, codec, p);
                        return ms.Length * 2 <= png.Length ? ms.ToArray() : png;
                    }
                }
            }
            catch (ArgumentException) { return png; }  // formato que o Windows não abre
        }

        static bool TemTransparencia(Bitmap b)
        {
            if (!Image.IsAlphaPixelFormat(b.PixelFormat)) return false;
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var linha = new byte[b.Width * 4];
                for (int y = 0; y < b.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), linha, 0, linha.Length);
                    for (int x = 3; x < linha.Length; x += 4) if (linha[x] != 255) return true;
                }
                return false;
            }
            finally { b.UnlockBits(d); }
        }

        static byte[] Compactar(byte[] d)
        {
            var ms = new MemoryStream();
            using (var z = new GZipStream(ms, CompressionMode.Compress)) z.Write(d, 0, d.Length);
            return ms.ToArray();
        }

        static byte[] Descompactar(byte[] d)
        {
            if (d.Length < 2 || d[0] != 0x1f || d[1] != 0x8b) return d;  // arquivo da versão anterior
            using (var z = new GZipStream(new MemoryStream(d), CompressionMode.Decompress))
            using (var ms = new MemoryStream()) { z.CopyTo(ms); return ms.ToArray(); }
        }

        void Inserir(Item novo)
        {
            int pos = Itens.FindIndex(x => x.Id == novo.Id);
            if (pos >= 0)
            {
                var velho = Itens[pos];
                novo.Fixado = velho.Fixado;
                novo.Colecao = velho.Colecao;
                if (novo.Origem == "") novo.Origem = velho.Origem;
                Itens.RemoveAt(pos);
            }
            novo.Quando = DateTime.Now;
            Itens.Insert(0, novo);
            Limpar();
            Salvar();
        }

        public void Remover(Item i)
        {
            Itens.Remove(i);
            Apagar(i);
            Salvar();
        }

        public void Fixar(Item i)
        {
            i.Fixado = !i.Fixado;
            if (!i.Fixado) i.Colecao = "";
            Salvar();
        }

        public void Colecionar(Item i, string colecao)
        {
            i.Colecao = colecao;
            i.Fixado = true;
            Salvar();
        }

        public string[] Colecoes()
        {
            return Itens.Where(i => i.Colecao != "").Select(i => i.Colecao).Distinct().OrderBy(x => x).ToArray();
        }

        public long BytesNoDisco()
        {
            return pasta == null ? 0 : new DirectoryInfo(pasta).GetFiles().Sum(f => f.Length);
        }

        public void ApagarTudoMenosFixados()
        {
            foreach (var i in Itens.Where(x => !x.Fixado).ToList()) { Itens.Remove(i); Apagar(i); }
            Salvar();
        }

        // Itens fixados nunca saem; os demais respeitam idade, quantidade e tamanho.
        public void Limpar()
        {
            DateTime limite = DateTime.Now.AddDays(-DiasGuardados);
            int n = 0;
            long total = Itens.Where(x => x.Fixado).Sum(x => x.Bytes);
            long texto = Itens.Where(x => x.Fixado && x.Tipo != Tipo.Imagem).Sum(x => x.Bytes);
            foreach (var i in Itens.ToList())
            {
                if (i.Fixado) continue;
                n++;
                total += i.Bytes;
                if (i.Tipo != Tipo.Imagem) texto += i.Bytes;
                if (i.Quando < limite || n > MaxItens || total > MaxBytesTotal || (i.Tipo != Tipo.Imagem && texto > MaxBytesTexto))
                { Itens.Remove(i); Apagar(i); }
            }
        }

        string Arquivo(string id) { return Path.Combine(pasta, id + ".bin"); }

        void Apagar(Item i)
        {
            if (i.Tipo != Tipo.Imagem) return;
            memoria.Remove(i.Id);
            if (pasta != null) try { File.Delete(Arquivo(i.Id)); } catch (IOException) { }
        }

        // Tudo é gravado cifrado para o usuário do Windows (DPAPI).
        static void Gravar(string caminho, byte[] dados)
        {
            string tmp = caminho + ".tmp";
            File.WriteAllBytes(tmp, ProtectedData.Protect(dados, null, DataProtectionScope.CurrentUser));
            if (File.Exists(caminho)) File.Replace(tmp, caminho, null); else File.Move(tmp, caminho);
        }

        static byte[] Ler(string caminho)
        {
            try { return ProtectedData.Unprotect(File.ReadAllBytes(caminho), null, DataProtectionScope.CurrentUser); }
            catch (IOException) { return null; }
            catch (CryptographicException) { return null; }
        }

        public void Salvar()
        {
            if (pasta == null) return;
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(-2);  // versão do formato; a primeira começava direto pela quantidade
                w.Write(Itens.Count);
                foreach (var i in Itens)
                {
                    w.Write(i.Id); w.Write((int)i.Tipo); w.Write(i.Texto);
                    w.Write(i.Quando.Ticks); w.Write(i.Fixado); w.Write(i.Bytes);
                    w.Write(i.Origem); w.Write(i.Colecao);
                }
            }
            try { Gravar(Path.Combine(pasta, "historico.dat"), Compactar(ms.ToArray())); }
            catch (IOException) { }  // antivírus segurando o arquivo: grava na próxima cópia
        }

        void Carregar()
        {
            byte[] d = Ler(Path.Combine(pasta, "historico.dat"));
            if (d != null)
                using (var r = new BinaryReader(new MemoryStream(Descompactar(d)), Encoding.UTF8))
                {
                    int n = r.ReadInt32();
                    bool nova = n == -2;
                    if (nova) n = r.ReadInt32();
                    for (int k = 0; k < n; k++)
                    {
                        var i = new Item { Id = r.ReadString(), Tipo = (Tipo)r.ReadInt32(), Texto = r.ReadString(),
                            Quando = new DateTime(r.ReadInt64()), Fixado = r.ReadBoolean(), Bytes = r.ReadInt64() };
                        if (nova) { i.Origem = r.ReadString(); i.Colecao = r.ReadString(); }
                        if (i.Tipo == Tipo.Texto && Svg.Parece(i.Texto))  // guardado antes de existir o tipo SVG
                        {
                            i.Tipo = Tipo.Svg;
                            i.Id = Hash(Tipo.Svg, Encoding.UTF8.GetBytes(i.Texto));
                        }
                        Itens.Add(i);
                    }
                }
            // apaga imagens órfãs para não sobrar nada no disco
            var vivos = new HashSet<string>(Itens.Select(i => i.Id));
            if (d != null)
                foreach (var f in Directory.GetFiles(pasta, "*.bin"))
                    if (!vivos.Contains(Path.GetFileNameWithoutExtension(f))) File.Delete(f);
        }
    }
}
