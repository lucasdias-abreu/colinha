using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Colinha;

class Testes
{
    static int falhas, total;
    static void Ok(bool c, string nome) { total++; if (!c) { falhas++; Console.WriteLine("FALHOU: " + nome); } }

    static int Main(string[] args)
    {
        if (args.Length > 0)  // pasta gravada pela versão anterior
        {
            var v = new Historico(args[0]);
            Ok(v.Itens.Count == 3 && v.Itens[2].Fixado && v.Itens[2].Texto == "fixo antigo" && v.Itens[0].Origem == "", "lê o histórico antigo");
            Ok(v.Imagem(v.Itens[0]) != null, "imagem antiga continua");
            Ok(v.Itens[1].Tipo == Tipo.Svg, "svg antigo vira tipo SVG");
            v.AdicionarTexto("novo", Tipo.Texto, "App");
            Ok(new Historico(args[0]).Itens.Count == 4, "regrava no formato novo");
        }
        foreach (var s in new[] { "#fff", "#3A86FF", "#3a86ff80", "rgb(10, 20, 30)", "rgba(10,20,30,0.5)", "hsl(120, 100%, 50%)", "  #000000;  " })
            Ok(Classificador.DeTexto(s) == Tipo.Cor, "cor " + s);
        foreach (var s in new[] { "#hashtag", "#12345", "rgb(300,1,1)", "cor #fff aqui", "hsl(1.2.3, 5%, 5%)" })
            Ok(Classificador.DeTexto(s) == Tipo.Texto, "não é cor " + s);
        Ok(Classificador.DeTexto("https://a.com/x?y=1") == Tipo.Link, "link");
        Ok(Classificador.DeTexto("veja https://a.com") == Tipo.Texto, "frase com link");
        Color c; Classificador.TentarCor("hsl(120, 100%, 50%)", out c);
        Ok(c.R == 0 && c.G == 255 && c.B == 0, "hsl verde");

        Ok(Transformar.Json("{\"a\":[1,-2.50e3,true,{}],\"b\":\"x\\\"{,}\"}") == "{\r\n  \"a\": [\r\n    1,\r\n    -2.50e3,\r\n    true,\r\n    {}\r\n  ],\r\n  \"b\": \"x\\\"{,}\"\r\n}", "json");
        foreach (var s in new[] { "", "{", "[1,]", "{a:1}", "[1] x", "texto", "[01]", new string('[', 5000) }) Ok(Transformar.Json(s) == null, "json inválido " + s.Take(9).Count());
        Ok(Transformar.SemEspacos("  a   b \r\n\r\n\r\n\r\n c\t d ") == "a b\n\nc d", "espaços");
        Ok(Transformar.UmaLinha(" a\r\n b  c ") == "a b c", "uma linha");
        Ok(Transformar.Titulo("JOÃO da silva") == "João Da Silva", "iniciais");

        const string q = "<svg width='10' height='10' viewBox='0 0 10 10' xmlns='http://www.w3.org/2000/svg'>";
        Ok(Classificador.DeTexto(q + "</svg>") == Tipo.Svg && Classificador.DeTexto("<?xml version='1.0'?>\n<!-- a -->" + q + "</svg>") == Tipo.Svg, "reconhece svg");
        Ok(Classificador.DeTexto("use <svg></svg>") == Tipo.Texto && Classificador.DeTexto("<div><svg></svg></div>") == Tipo.Texto, "não é svg");
        Ok(Svg.Medidas(q) == "10 x 10", "medidas");
        Func<string, int, int, Color> px = (corpo, x, y) => { using (var b = Svg.Desenhar(q + corpo + "</svg>", 100, 100)) return b.GetPixel(x, y); };
        Ok(px("<path d='M0 0h5v5H0z' fill='#f00'/>", 25, 25).R == 255 && px("<path d='M0 0h5v5H0z'/>", 75, 75).A == 0, "path");
        Ok(px("<path d='M0 5a5 5 0 1110 0 5 5 0 01-10 0' fill='lime'/>", 50, 50).G == 255, "arco com bandeiras coladas");
        Ok(px("<path fill-rule='evenodd' d='M0 0h10v10H0zM3 3h4v4H3z'/>", 50, 50).A == 0, "evenodd");
        Ok(px("<style>.a{fill:blue}</style><g class='a'><rect width='10' height='10'/></g>", 50, 50).B == 255, "classe css");
        Ok(px("<clipPath id='c'><rect width='5' height='10'/></clipPath><g clip-path='url(#c)'><rect width='10' height='10'/></g>", 75, 50).A == 0, "recorte");
        Ok(px("<rect width='10' height='10' fill='var(--fill-0, red)' fill-opacity='.5'/>", 50, 50).A / 10 == 12, "variável e opacidade");
        var dg = "<linearGradient id='g' x1='0' y1='0' x2='10' y2='0' gradientUnits='userSpaceOnUse'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><rect width='10' height='10' fill='url(#g)'/>";
        Ok(px(dg, 5, 50).R > 220 && px(dg, 95, 50).B > 220, "degradê");
        Ok(Svg.Desenhar("<svg><a></svg>", 50, 50) == null, "svg quebrado");
        Ok(Svg.Desenhar(q + "<g id='a'><use href='#a'/><use href='#a'/></g></svg>", 50, 50) != null, "referência circular não trava");

        var pasta = Path.Combine(Path.GetTempPath(), "colinha-teste-" + Guid.NewGuid());
        var h = new Historico(pasta);
        h.AdicionarTexto("fixo", Tipo.Texto);
        h.Fixar(h.Itens[0]);
        h.AdicionarTexto("segredo-unico-123", Tipo.Texto);
        h.AdicionarTexto("segredo-unico-123", Tipo.Texto);
        Ok(h.Itens.Count == 2, "sem duplicados");
        h.AdicionarImagem(new byte[] { 1, 2, 3 }, 1, 1);
        h.AdicionarImagem(new byte[Historico.MaxBytesImagem + 1], 9, 9);
        h.AdicionarTexto(new string('a', Historico.MaxCaracteres + 1), Tipo.Texto);
        Ok(h.Itens.Count == 3, "grandes demais ignorados");

        var r = new Historico(pasta);
        Ok(r.Itens.Count == 3 && r.Itens.Any(i => i.Fixado && i.Texto == "fixo"), "recarrega");
        Ok(r.Imagem(r.Itens[0]).SequenceEqual(new byte[] { 1, 2, 3 }), "imagem volta igual");

        r.AdicionarTexto("de fora", Tipo.Texto, "Figma");
        r.Colecionar(r.Itens[0], "Trabalho");
        r.AdicionarTexto("de fora", Tipo.Texto);
        r = new Historico(pasta);
        Ok(r.Itens[0].Origem == "Figma" && r.Itens[0].Colecao == "Trabalho" && r.Itens[0].Fixado, "origem e coleção persistem");
        Ok(r.Colecoes().SequenceEqual(new[] { "Trabalho" }), "lista de coleções");
        r.Fixar(r.Itens[0]);
        Ok(r.Itens[0].Colecao == "" && !r.Itens[0].Fixado, "soltar tira da coleção");

        foreach (var i in r.Itens) i.Quando = DateTime.Now.AddDays(-31);
        r.Limpar();
        Ok(r.Itens.Count == 1 && r.Itens[0].Fixado, "vencidos saem, fixado fica");
        Ok(Directory.GetFiles(pasta, "*.bin").Length == 0, "arquivo da imagem apagado");

        for (int n = 0; n < Historico.MaxItens + 30; n++) r.AdicionarTexto("item " + n, Tipo.Texto);
        Ok(r.Itens.Count == Historico.MaxItens + 1, "limite de itens");
        r.ApagarTudoMenosFixados();
        for (int n = 0; n < 10; n++) { var b = new byte[7 * 1024 * 1024]; b[0] = (byte)n; r.AdicionarImagem(b, 1, 1); }
        long disco = Directory.GetFiles(pasta).Sum(f => new FileInfo(f).Length);
        Ok(disco <= Historico.MaxBytesTotal + 100000, "limite de disco: " + disco);
        Directory.Delete(pasta, true);
        using (var foto = new Bitmap(900, 700))
        using (var ms = new MemoryStream())
        {
            var rnd = new Random(1);
            for (int y = 0; y < 700; y++)
                for (int x = 0; x < 900; x++) { int v = (x + y) / 8 + rnd.Next(20); foto.SetPixel(x, y, Color.FromArgb(v % 256, x / 4, y / 3)); }
            foto.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            var menor = Historico.Encolher(ms.ToArray());
            Ok(menor.Length * 2 <= ms.Length && menor[0] == 0xFF, "foto vira JPEG: " + ms.Length + " -> " + menor.Length);
            foto.SetPixel(0, 0, Color.Transparent);
            ms.SetLength(0);
            foto.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            Ok(Historico.Encolher(ms.ToArray()).Length == ms.Length, "transparente continua PNG");
            Console.WriteLine("foto de teste: " + ms.Length / 1024 + " KB -> " + menor.Length / 1024 + " KB");
        }
        Console.WriteLine((total - falhas) + "/" + total + " testes passaram");
        return falhas;
    }
}
