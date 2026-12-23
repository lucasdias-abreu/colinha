// Janela, bandeja, atalho global e captura da área de transferência (Windows).
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Colinha
{
    static class Win
    {
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint acesso, bool herda, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint f, System.Text.StringBuilder s, ref uint n);

        static readonly Dictionary<string, string> nomes = new Dictionary<string, string>();

        // Nome do programa dono da cópia; se não houver, o da janela em uso. "" quando é a própria Colinha.
        public static string Origem()
        {
            uint eu = (uint)Process.GetCurrentProcess().Id, pid;
            IntPtr dono = GetClipboardOwner();
            GetWindowThreadProcessId(dono != IntPtr.Zero ? dono : GetForegroundWindow(), out pid);
            if (pid == 0 || pid == eu) return "";
            IntPtr h = OpenProcess(0x1000, false, pid);  // só consulta básica
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new System.Text.StringBuilder(1024);
                uint n = 1024;
                if (!QueryFullProcessImageName(h, 0, sb, ref n)) return "";
                string caminho = sb.ToString(), nome;
                if (nomes.TryGetValue(caminho, out nome)) return nome;
                try { nome = FileVersionInfo.GetVersionInfo(caminho).FileDescription; } catch (IOException) { }
                if (string.IsNullOrWhiteSpace(nome)) nome = Path.GetFileNameWithoutExtension(caminho);
                return nomes[caminho] = nome.Trim();
            }
            finally { CloseHandle(h); }
        }

        public static readonly bool Real = Environment.OSVersion.Platform == PlatformID.Win32NT;
    }

    // O Windows reserva Win+V para o histórico dele. Este gancho troca o V por F24 enquanto
    // Win está pressionada, e a Colinha registra Win+F24. Nenhuma outra tecla é alterada ou guardada.
    // Fica numa linha de execução própria para nunca atrasar a digitação.
    static class WinV
    {
        delegate IntPtr Gancho(int codigo, IntPtr msg, IntPtr dados);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int tipo, Gancho g, IntPtr modulo, uint linha);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int codigo, IntPtr msg, IntPtr dados);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int tecla);
        [DllImport("user32.dll")] static extern void keybd_event(byte tecla, byte scan, uint opcoes, UIntPtr extra);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string nome);

        static readonly Gancho gancho = Tecla;  // guardado para o coletor de lixo não apagar
        static bool segurando;

        static bool Baixa(int tecla) { return (GetAsyncKeyState(tecla) & 0x8000) != 0; }

        static IntPtr Tecla(int codigo, IntPtr msg, IntPtr dados)
        {
            if (codigo == 0 && Marshal.ReadInt32(dados) == 0x56)  // V
            {
                bool desce = (int)msg == 0x100 || (int)msg == 0x104;
                if (!desce && segurando) { segurando = false; return (IntPtr)1; }
                if (desce && segurando) return (IntPtr)1;  // repetição da tecla segurada
                if (desce && (Baixa(0x5B) || Baixa(0x5C)) && !Baixa(0x10) && !Baixa(0x11) && !Baixa(0x12))
                {
                    segurando = true;
                    keybd_event(0x87, 0, 0, UIntPtr.Zero);
                    keybd_event(0x87, 0, 2, UIntPtr.Zero);
                    return (IntPtr)1;
                }
            }
            return CallNextHookEx(IntPtr.Zero, codigo, msg, dados);
        }

        public static bool Ligar(IntPtr janela)
        {
            if (Win.RegisterHotKey(janela, 1, 0x0008 | 0x4000, 0x56)) return true;  // Win+V livre: nem precisa do gancho
            if (!Win.RegisterHotKey(janela, 1, 0x0008 | 0x4000, 0x87)) return false;
            bool ok = false;
            using (var pronto = new ManualResetEvent(false))
            {
                new Thread(() =>
                {
                    ok = SetWindowsHookEx(13, gancho, GetModuleHandle(null), 0) != IntPtr.Zero;
                    pronto.Set();
                    if (ok) Application.Run();
                }) { IsBackground = true }.Start();
                pronto.WaitOne();
            }
            return ok;
        }
    }

    class Janela : Form
    {
        const string Nome = "Colinha";
        const string ChaveRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static readonly Color Fundo = Color.FromArgb(10, 9, 13), Linha = Color.FromArgb(46, 39, 62),
            Selecao = Color.FromArgb(48, 36, 76), Claro = Color.FromArgb(240, 237, 248), Fraco = Color.FromArgb(150, 141, 170),
            Tecla = Color.FromArgb(34, 29, 46), Lilas = Color.FromArgb(178, 142, 255);
        readonly Aviso copiado;
        DateTime silencioAte;
        bool avisar = true;
        static readonly string[] TiposFiltro = { "Todos os tipos", "Texto", "Links", "Imagens", "Cores", "Arquivos", "SVG" };

        string[] Filtros { get { return TiposFiltro.Concat(hist.Colecoes()).ToArray(); } }

        const string Interno = "Colinha.NaoGuardar";
        readonly List<Item> marcados = new List<Item>();
        readonly Queue<DateTime> ritmo = new Queue<DateTime>();
        readonly System.Windows.Forms.Timer vida = new System.Windows.Forms.Timer { Interval = 33 };
        string ultimoId;
        DateTime ultimaCopia, inicioBusca;
        float olharX, olharY;
        bool ocupado;  // menu, diálogo ou conta-gotas aberto: não esconder
        IntPtr iconeSono;
        string atalho = "Win+V";

        readonly Historico hist;
        readonly TextBox busca = new TextBox();
        readonly ListBox lista = new ListBox();
        readonly Panel moldura = new Panel(), previa = new Panel(), botaoTipo = new Panel(), rodape = new Panel();
        readonly ContextMenuStrip acoes = new ContextMenuStrip(), tipos = new ContextMenuStrip();
        readonly Dictionary<string, Image> miniaturas = new Dictionary<string, Image>();
        readonly Font pequena = new Font("Segoe UI", 8.5f), negrito = new Font("Segoe UI", 8.5f, FontStyle.Bold), mono = new Font("Consolas", 11f);
        readonly float escala;
        NotifyIcon bandeja;
        Image grande;
        string grandeId, aviso;
        int filtro;
        bool pausado, sair;
        IntPtr anterior;

        int S(int v) { return (int)(v * escala); }

        static GraphicsPath Arredondado(Rectangle r, int raio)
        {
            var p = new GraphicsPath();
            int d = raio * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Caixa(Graphics g, Color c, Rectangle r, int raio)
        {
            var antes = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Arredondado(r, raio))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
            g.SmoothingMode = antes;
        }

        public Janela(Historico h)
        {
            hist = h;
            using (var g = CreateGraphics()) escala = g.DpiX / 96f;
            copiado = new Aviso(escala);
            Text = Nome;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            ClientSize = new Size(S(760), S(480));
            BackColor = Fundo;
            ForeColor = Claro;
            Font = new Font("Segoe UI", 10f);
            using (var p = Arredondado(new Rectangle(0, 0, Width, Height), S(12))) Region = new Region(p);

            busca.SetBounds(S(18), S(16), S(550), S(28));
            busca.BorderStyle = BorderStyle.None;
            busca.BackColor = Fundo; busca.ForeColor = Claro;
            busca.Font = new Font("Segoe UI", 13f);
            busca.TextChanged += (s, e) => { aviso = null; Atualizar(); };
            busca.HandleCreated += (s, e) => { if (Win.Real) Win.SendMessage(busca.Handle, 0x1501, (IntPtr)1, "Buscar no histórico..."); };

            botaoTipo.SetBounds(S(580), S(13), S(166), S(30));
            botaoTipo.Cursor = Cursors.Hand;
            botaoTipo.Paint += (s, e) =>
            {
                Caixa(e.Graphics, Tecla, new Rectangle(0, 0, botaoTipo.Width - 1, botaoTipo.Height - 1), S(7));
                Escrever(e.Graphics, Filtros[Math.Min(filtro, Filtros.Length - 1)], Font, Claro, new Rectangle(S(10), 0, botaoTipo.Width - S(34), botaoTipo.Height), false);
                Escrever(e.Graphics, "▾", Font, Fraco, new Rectangle(botaoTipo.Width - S(24), 0, S(20), botaoTipo.Height), false);
            };
            botaoTipo.MouseClick += (s, e) =>
            {
                tipos.Items.Clear();
                var nomes = Filtros;
                for (int n = 0; n < nomes.Length; n++)
                {
                    int k = n;
                    if (n == TiposFiltro.Length) tipos.Items.Add(new ToolStripSeparator());
                    tipos.Items.Add(nomes[n], null, (o, x) => { filtro = k; Atualizar(); busca.Focus(); });
                }
                Tema.Aplicar(tipos);
                tipos.Show(botaoTipo, 0, botaoTipo.Height + S(4));
            };

            moldura.SetBounds(S(8), S(64), S(292), S(370));
            lista.SetBounds(0, 0, moldura.Width + SystemInformation.VerticalScrollBarWidth, moldura.Height);  // barra escondida
            lista.BorderStyle = BorderStyle.None;
            lista.BackColor = Fundo;
            lista.DrawMode = DrawMode.OwnerDrawVariable;
            lista.IntegralHeight = false;
            lista.MeasureItem += (s, e) => e.ItemHeight = e.Index >= 0 && lista.Items[e.Index] is string ? S(28) : S(40);
            lista.DrawItem += DesenharItem;
            lista.SelectedIndexChanged += (s, e) =>
            {
                if (lista.SelectedItem is string && lista.SelectedIndex + 1 < lista.Items.Count) lista.SelectedIndex++;
                previa.Invalidate();
                rodape.Invalidate();
                Olhar();
            };
            lista.DoubleClick += (s, e) => { if (ModifierKeys == Keys.None) Colar(); };
            lista.MouseDown += (s, e) =>
            {
                int n = lista.IndexFromPoint(e.Location);
                if (ModifierKeys == Keys.Control && n >= 0 && lista.Items[n] is Item) { lista.SelectedIndex = n; Marcar(); }
                else if (e.Button == MouseButtons.Right && n >= 0 && lista.Items[n] is Item) { lista.SelectedIndex = n; MostrarAcoes(); }
            };
            moldura.Controls.Add(lista);

            previa.SetBounds(S(309), S(57), S(451), S(382));
            previa.Paint += DesenharPrevia;

            rodape.SetBounds(0, S(440), S(760), S(40));
            rodape.Paint += DesenharRodape;
            rodape.MouseClick += (s, e) => { if (e.X > rodape.Width - S(124)) MostrarAcoes(); };

            vida.Tick += (s, e) => Viver();

            Controls.AddRange(new Control[] { busca, botaoTipo, moldura, previa, rodape });
            KeyDown += Teclas;
            Deactivate += (s, e) => { if (Win.Real && !ocupado && !acoes.Visible && !tipos.Visible) Esconder(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Linha))
            {
                e.Graphics.DrawLine(p, 0, S(56), Width, S(56));
                e.Graphics.DrawLine(p, S(308), S(56), S(308), S(440));
                e.Graphics.DrawLine(p, 0, S(439), Width, S(439));
                using (var borda = Arredondado(new Rectangle(0, 0, Width - 1, Height - 1), S(12))) e.Graphics.DrawPath(p, borda);
            }
        }

        // ---------- ações ----------
        void MostrarAcoes()
        {
            var i = Atual;
            if (i == null) return;
            acoes.Items.Clear();
            Acao(acoes.Items, marcados.Count > 0 ? "Colar os " + marcados.Count + " juntos" : "Colar", "Enter", () => Colar());
            Acao(acoes.Items, "Copiar sem colar", "Ctrl+C", () => Colar(false));
            Acao(acoes.Items, marcados.Contains(i) ? "Desmarcar" : "Marcar para juntar", "Ctrl+Espaço", Marcar);
            acoes.Items.Add(new ToolStripSeparator());
            if (i.Tipo != Tipo.Imagem && i.Tipo != Tipo.Arquivo && i.Tipo != Tipo.Svg)
            {
                var t = new ToolStripMenuItem("Transformar texto");
                Acao(t.DropDownItems, "MAIÚSCULAS", "", () => Mudar(Transformar.Maiusculas));
                Acao(t.DropDownItems, "minúsculas", "", () => Mudar(Transformar.Minusculas));
                Acao(t.DropDownItems, "Iniciais Maiúsculas", "", () => Mudar(Transformar.Titulo));
                Acao(t.DropDownItems, "Tirar espaços sobrando", "", () => Mudar(Transformar.SemEspacos));
                Acao(t.DropDownItems, "Juntar em uma linha", "", () => Mudar(Transformar.UmaLinha));
                Acao(t.DropDownItems, "Formatar JSON", "", () => Mudar(Transformar.Json));
                acoes.Items.Add(t);
            }
            var c = new ToolStripMenuItem("Coleção");
            foreach (var nome in Historico.ColecoesPadrao.Union(hist.Colecoes()))
            {
                string qual = nome;
                Acao(c.DropDownItems, (i.Colecao == nome ? "✓ " : "") + nome, "", () => { hist.Colecionar(i, qual); Atualizar(); });
            }
            c.DropDownItems.Add(new ToolStripSeparator());
            Acao(c.DropDownItems, "Nova coleção...", "", () => NovaColecao(i));
            if (i.Colecao != "") Acao(c.DropDownItems, "Tirar da coleção", "", () => { hist.Colecionar(i, ""); Atualizar(); });
            acoes.Items.Add(c);
            Acao(acoes.Items, i.Fixado ? "Soltar" : "Fixar", "Ctrl+P", Fixar);
            Acao(acoes.Items, "Conta-gotas", "Ctrl+G", PegarCor);
            acoes.Items.Add(new ToolStripSeparator());
            Acao(acoes.Items, "Apagar", "Ctrl+Del", Apagar);
            Tema.Aplicar(acoes);
            acoes.Show(rodape, new Point(rodape.Width - S(8), 0), ToolStripDropDownDirection.AboveLeft);
        }

        static void Acao(ToolStripItemCollection onde, string nome, string tecla, Action fazer)
        {
            onde.Add(new ToolStripMenuItem(nome, null, (s, e) => fazer()) { ShortcutKeyDisplayString = tecla });
        }

        void Fixar() { if (Atual != null) { hist.Fixar(Atual); Atualizar(); } }

        void Apagar()
        {
            var i = Atual;
            if (i == null) return;
            marcados.Remove(i);
            hist.Remover(i);
            Atualizar();
        }

        void Marcar()
        {
            var i = Atual;
            if (i == null) return;
            if (i.Tipo == Tipo.Imagem) { Avisar("Imagens não dá para juntar. Marque textos, links, cores ou arquivos."); return; }
            if (!marcados.Remove(i)) marcados.Add(i);
            aviso = null;
            lista.Invalidate(); rodape.Invalidate();
        }

        // O resultado entra como item novo, já selecionado; o original continua no histórico.
        void Mudar(Func<string, string> como)
        {
            var i = Atual;
            if (i == null) return;
            string novo = como(i.Texto);
            if (novo == null) { Avisar("Isso não é um JSON válido."); return; }
            if (novo == i.Texto) { Avisar("Já está assim."); return; }
            if (!hist.AdicionarTexto(novo, Classificador.DeTexto(novo), i.Origem)) { Avisar("O resultado ficou grande demais."); return; }
            filtro = 0;
            busca.Text = "";
            Atualizar();
            lista.SelectedItem = hist.Itens[0];
            Avisar("Pronto. Enter cola o resultado.");
        }

        void NovaColecao(Item i)
        {
            ocupado = true;
            string nome;
            using (var d = new Pergunta("Nome da coleção", escala)) nome = d.ShowDialog(this) == DialogResult.OK ? d.Resposta : "";
            ocupado = false;
            if (nome != "") hist.Colecionar(i, nome);
            Atualizar();
            Activate();
            busca.Focus();
        }

        void PegarCor()
        {
            if (ocupado) return;
            ocupado = true;
            Esconder();
            Application.DoEvents();
            Thread.Sleep(180);  // espera a janela e o menu sumirem da tela
            string cor;
            using (var c = new ContaGotas(escala)) cor = c.ShowDialog() == DialogResult.OK ? c.Hex : null;
            ocupado = false;
            GC.Collect();
            if (cor == null) return;
            if (pausado) { hist.AdicionarTexto(cor, Tipo.Cor); Confirmar(Humor.Cor, "Cor copiada", cor); }
            try { Clipboard.SetDataObject(cor, true, 5, 50); } catch (ExternalException) { }
        }

        // ---------- personagem ----------
        bool Procurando { get { return !pausado && lista.Items.Count == 0; } }

        void Olhar() { if (Visible) vida.Start(); }

        // Só roda com a janela aberta, e para assim que os olhos chegam ao lugar.
        void Viver()
        {
            float ax = 0, ay = 0;
            if (Atual != null)
            {
                var r = lista.GetItemRectangle(lista.SelectedIndex);
                ax = 0.5f;
                ay = Math.Max(-1, Math.Min(0, (r.Y + r.Height / 2f) / lista.Height - 1));
            }
            olharX += (ax - olharX) * 0.35f;
            olharY += (ay - olharY) * 0.35f;
            bool chegou = Math.Abs(ax - olharX) + Math.Abs(ay - olharY) < 0.02f;
            rodape.Invalidate(new Rectangle(0, 0, S(46), rodape.Height));
            if (Procurando) previa.Invalidate(new Rectangle(0, 0, previa.Width, S(230)));
            if (!Visible || (chegou && !Procurando && !pausado)) vida.Stop();
        }

        Pose PoseNaJanela()
        {
            double ms = (DateTime.Now - inicioBusca).TotalMilliseconds;
            var h = pausado ? Humor.Dormindo : Procurando ? Humor.Procurando : Humor.Normal;
            var p = Personagem.Posar(h, ms + 400, Color.White, Personagem.Tarde(DateTime.Now));
            if (h == Humor.Normal) { p.DX = olharX; p.DY = olharY; }
            return p;
        }

        void Pausar(bool sim)
        {
            pausado = sim;
            var antes = iconeSono;
            iconeSono = IntPtr.Zero;
            if (sim)
            {
                int lado = SystemInformation.SmallIconSize.Width;
                using (var b = new Bitmap(lado, lado))
                {
                    using (var g = Graphics.FromImage(b))
                        Personagem.Desenhar(g, new RectangleF(0, 0, lado, lado), Personagem.Posar(Humor.Dormindo, 500, Color.White, false));
                    iconeSono = b.GetHicon();
                }
            }
            bandeja.Icon = sim ? Icon.FromHandle(iconeSono) : Icone();
            bandeja.Text = sim ? Nome + " (dormindo)" : Nome + " (" + atalho + ")";
            if (antes != IntPtr.Zero) Win.DestroyIcon(antes);
            silencioAte = DateTime.MinValue;
            Confirmar(sim ? Humor.Dormindo : Humor.Acordou, sim ? "Captura pausada" : "Acordei!", sim ? "Nada será guardado" : "Voltei a guardar o que você copia");
        }

        void MostrarConsumo()
        {
            var p = Process.GetCurrentProcess();
            double ligada = Math.Max(1, (DateTime.Now - p.StartTime).TotalSeconds);
            double cpu = p.TotalProcessorTime.TotalSeconds;
            const double MB = 1024 * 1024;
            MessageBox.Show(string.Format(
                "Memória em uso: {0:0.0} MB\nMemória só dela: {1:0.0} MB\nPico de memória: {2:0.0} MB\n\n" +
                "Processador: {3:0.00}% em média\n({4:0.0} s de trabalho em {5:0} min aberta)\n\n" +
                "Disco: {6:0.0} MB de {7:0} MB\nItens guardados: {8} de {9}",
                p.WorkingSet64 / MB, p.PrivateMemorySize64 / MB, p.PeakWorkingSet64 / MB,
                100 * cpu / ligada / Environment.ProcessorCount, cpu, ligada / 60,
                hist.BytesNoDisco() / MB, Historico.MaxBytesTotal / MB, hist.Itens.Count, Historico.MaxItens), "Consumo da Colinha");
        }

        // ---------- bandeja, atalho e captura ----------
        public void Iniciar()
        {
            var menu = new ContextMenuStrip();
            var abrir = new ToolStripMenuItem("Abrir", null, (s, e) => Abrir());
            menu.Items.Add(abrir);
            var pausa = new ToolStripMenuItem("Pausar captura");
            pausa.Click += (s, e) => { Pausar(!pausado); pausa.Checked = pausado; };
            menu.Items.Add(pausa);
            menu.Items.Add("Conta-gotas", null, (s, e) => PegarCor());
            var inicio = new ToolStripMenuItem("Iniciar com o Windows") { Checked = IniciaComWindows() };
            inicio.Click += (s, e) => { DefinirInicio(!inicio.Checked); inicio.Checked = IniciaComWindows(); };
            menu.Items.Add(inicio);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Colinha"))
                avisar = k == null || !"0".Equals(k.GetValue("Avisar"));
            var opcao = new ToolStripMenuItem("Mostrar reações e avisos") { Checked = avisar };
            opcao.Click += (s, e) =>
            {
                avisar = !avisar; opcao.Checked = avisar;
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Colinha")) k.SetValue("Avisar", avisar ? "1" : "0");
            };
            menu.Items.Add(opcao);
            menu.Items.Add("Ver consumo", null, (s, e) => MostrarConsumo());
            menu.Items.Add("Apagar histórico (mantém fixados)", null, (s, e) =>
            {
                if (MessageBox.Show("Apagar todos os itens não fixados?", Nome, MessageBoxButtons.YesNo) == DialogResult.Yes)
                { hist.ApagarTudoMenosFixados(); LiberarImagens(); Atualizar(); }
            });
            menu.Items.Add("Sair", null, (s, e) => { sair = true; bandeja.Visible = false; Application.Exit(); });
            Tema.Aplicar(menu, true);
            bandeja = new NotifyIcon { Icon = Icone(), Text = Nome, ContextMenuStrip = menu, Visible = true };
            bandeja.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Abrir(); };

            IntPtr h = Handle;  // cria a janela sem mostrá-la
            Win.AddClipboardFormatListener(h);
            bool ok = WinV.Ligar(h);
            if (!ok)  // plano B
            {
                atalho = "Ctrl+Shift+V";
                ok = Win.RegisterHotKey(h, 2, 0x0002 | 0x0004 | 0x4000, (uint)Keys.V);
            }
            abrir.ShortcutKeyDisplayString = ok ? atalho : "";
            bandeja.Text = ok ? Nome + " (" + atalho + ")" : Nome;
            bandeja.ShowBalloonTip(4000, Nome, ok ? "Rodando aqui na bandeja. Use " + atalho + "."
                : "Não consegui registrar um atalho. Clique neste ícone para abrir.", ToolTipIcon.Info);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x031D && !pausado) Capturar();   // WM_CLIPBOARDUPDATE
            else if (m.Msg == 0x0312) { if (Visible) Esconder(); else if (!ocupado) Abrir(); }  // WM_HOTKEY
            base.WndProc(ref m);
        }

        void Confirmar(Humor h, string titulo, string detalhe, Color cor = default(Color))
        {
            if (!avisar || Visible || DateTime.Now < silencioAte) return;
            detalhe = detalhe.Length > 80 ? detalhe.Substring(0, 80) : detalhe;
            copiado.Mostrar(h, titulo, detalhe.Replace("\r", " ").Replace("\n", " ").Trim(), cor);
        }

        // Alguns programas avisam duas vezes por cópia; a repetição imediata não conta para a tontura.
        void Reagir(Humor h, string titulo, string detalhe, Color cor = default(Color))
        {
            string id = hist.Itens[0].Id;
            var agora = DateTime.Now;
            bool repetida = id == ultimoId && (agora - ultimaCopia).TotalMilliseconds < 400;
            ultimoId = id;
            ultimaCopia = agora;
            if (repetida) return;
            ritmo.Enqueue(agora);
            while ((agora - ritmo.Peek()).TotalSeconds > 5) ritmo.Dequeue();
            if (ritmo.Count >= 6) Confirmar(Humor.Tonto, "Calma, tô tonto!", ritmo.Count + " cópias em 5 segundos, todas guardadas");
            else Confirmar(h, titulo, detalhe, cor);
        }

        void Assustar() { Confirmar(Humor.Susto, "Grande demais para guardar", "Ainda dá para colar normalmente"); }

        // Gerenciadores de senha marcam o que copiam para não entrar em históricos.
        static bool Sigiloso(IDataObject d)
        {
            if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")) return true;
            var ms = d.GetData("CanIncludeInClipboardHistory") as MemoryStream;
            return ms != null && ms.Length >= 4 && ms.ToArray()[0] == 0;
        }

        void Capturar()
        {
            for (int tentativa = 0; tentativa < 5; tentativa++)
            {
                try
                {
                    var d = Clipboard.GetDataObject();
                    if (d == null || d.GetDataPresent(Interno)) return;
                    if (Sigiloso(d)) { Confirmar(Humor.Sigiloso, "Não vi nada!", "Conteúdo protegido, não guardei"); return; }
                    string origem = Win.Origem();
                    if (d.GetDataPresent(DataFormats.FileDrop))
                    {
                        var arqs = d.GetData(DataFormats.FileDrop) as string[];
                        if (arqs != null && hist.AdicionarTexto(string.Join("\n", arqs), Tipo.Arquivo, origem))
                            Reagir(Humor.Copiou, arqs.Length == 1 ? "Arquivo copiado" : arqs.Length + " arquivos copiados", Path.GetFileName(arqs[0]));
                    }
                    else if (d.GetDataPresent(DataFormats.UnicodeText))
                    {
                        var t = d.GetData(DataFormats.UnicodeText) as string;
                        if (t != null && !string.IsNullOrWhiteSpace(t))
                        {
                            var tipo = Classificador.DeTexto(t);
                            var nome = tipo == Tipo.Cor ? "Cor copiada" : tipo == Tipo.Link ? "Link copiado" : tipo == Tipo.Svg ? "SVG copiado" : "Texto copiado";
                            Color cor;
                            Classificador.TentarCor(t, out cor);
                            if (hist.AdicionarTexto(t, tipo, origem))
                                Reagir(tipo == Tipo.Cor ? Humor.Cor : tipo == Tipo.Link ? Humor.Link : Humor.Copiou, nome, tipo == Tipo.Svg ? Svg.Medidas(t) : t, Color.FromArgb(255, cor));
                            else Assustar();
                        }
                    }
                    else if (Clipboard.ContainsImage() || d.GetDataPresent("PNG")) CapturarImagem(d, origem);
                    if (Visible) Atualizar();
                    return;
                }
                catch (ExternalException) { Thread.Sleep(40); }  // outro programa está usando
            }
        }

        void CapturarImagem(IDataObject d, string origem)
        {
            var png = d.GetData("PNG") as MemoryStream;  // preserva transparência
            using (var img = png != null ? Image.FromStream(png) : Clipboard.GetImage())
            {
                if (img == null) return;
                byte[] bytes;
                if (png != null) bytes = png.ToArray();
                else using (var ms = new MemoryStream()) { img.Save(ms, ImageFormat.Png); bytes = ms.ToArray(); }
                if (hist.AdicionarImagem(bytes, img.Width, img.Height, origem)) Reagir(Humor.Copiou, "Imagem copiada", img.Width + " x " + img.Height);
                else Assustar();
            }
            GC.Collect();  // uma captura de tela ocupa dezenas de MB enquanto é processada
        }

        // ---------- abrir, colar, teclado ----------
        void Abrir()
        {
            if (Win.Real) anterior = Win.GetForegroundWindow();
            hist.Limpar();
            filtro = 0;
            aviso = null;
            busca.Text = "";
            inicioBusca = DateTime.Now;
            Atualizar();
            if (lista.Items.Count > 0) { lista.SelectedIndex = 1; lista.TopIndex = 0; }
            var tela = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(tela.X + (tela.Width - Width) / 2, tela.Y + (tela.Height - Height) / 3);
            Show();
            Activate();
            if (Win.Real) Win.SetForegroundWindow(Handle);
            busca.Focus();
            Olhar();
        }

        void Esconder()
        {
            Hide();
            vida.Stop();
            marcados.Clear();
            LiberarImagens();
            GC.Collect();
        }

        void LiberarImagens()
        {
            foreach (var i in miniaturas.Values) if (i != null) i.Dispose();
            miniaturas.Clear();
            if (grande != null) grande.Dispose();
            grande = null; grandeId = null;
        }

        Item Atual { get { return lista.SelectedItem as Item; } }

        void Colar() { Colar(true); }

        void Colar(bool colar)
        {
            var i = Atual;
            if (i == null) return;
            int quantos = marcados.Count;
            silencioAte = colar ? DateTime.Now.AddMilliseconds(700) : DateTime.MinValue;
            if (!colar) Hide();  // para o aviso aparecer
            try
            {
                if (quantos > 0) Clipboard.SetDataObject(Juntos(), true, 5, 50);
                else if (i.Tipo == Tipo.Imagem)
                {
                    var b = hist.Imagem(i);
                    if (b == null) return;
                    var d = new DataObject();
                    var img = Image.FromStream(new MemoryStream(b));
                    var png = new MemoryStream();
                    img.Save(png, ImageFormat.Png);  // o item pode estar guardado como JPEG
                    d.SetData("PNG", false, png);
                    d.SetImage(img);
                    Clipboard.SetDataObject(d, true, 5, 50);
                }
                else if (i.Tipo == Tipo.Arquivo)
                {
                    var c = new StringCollection();
                    c.AddRange(i.Texto.Split('\n').Where(p => File.Exists(p) || Directory.Exists(p)).ToArray());
                    if (c.Count == 0) { Avisar("Esses arquivos não existem mais."); return; }
                    Clipboard.SetFileDropList(c);
                }
                else Clipboard.SetDataObject(i.Texto, true, 5, 50);
            }
            catch (ExternalException) { Avisar("A área de transferência está ocupada. Tente de novo."); return; }
            Esconder();
            if (colar && Win.Real && anterior != IntPtr.Zero)
            {
                Win.SetForegroundWindow(anterior);
                Thread.Sleep(80);
                SendKeys.SendWait("^v");
                silencioAte = DateTime.MinValue;
                Confirmar(Humor.Colou, quantos > 0 ? quantos + " itens colados" : "Colado", quantos > 0 ? "Na ordem em que você marcou" : UmaLinha(i));
                silencioAte = DateTime.Now.AddMilliseconds(400);
            }
            else if (!colar && quantos > 0) Confirmar(Humor.Copiou, quantos + " itens copiados juntos", "É só colar");
        }

        // Só arquivos: viram uma lista de arquivos. Qualquer mistura: texto, um por linha.
        DataObject Juntos()
        {
            var d = new DataObject();
            if (marcados.All(m => m.Tipo == Tipo.Arquivo))
            {
                var c = new StringCollection();
                c.AddRange(marcados.SelectMany(m => m.Texto.Split('\n')).Distinct().Where(x => File.Exists(x) || Directory.Exists(x)).ToArray());
                if (c.Count > 0) d.SetFileDropList(c);
            }
            d.SetText(string.Join("\r\n", marcados.Select(m => m.Tipo == Tipo.Arquivo ? m.Texto.Replace("\n", "\r\n") : m.Texto)));
            d.SetData(Interno, "1");  // as partes já estão no histórico
            return d;
        }

        void Teclas(object s, KeyEventArgs e)
        {
            bool usada = true;
            if (e.KeyCode == Keys.Escape && marcados.Count > 0) { marcados.Clear(); lista.Invalidate(); rodape.Invalidate(); }
            else if (e.KeyCode == Keys.Escape) Esconder();
            else if (e.Control && e.KeyCode == Keys.Space) Marcar();
            else if (e.Control && e.KeyCode == Keys.G) PegarCor();
            else if (e.KeyCode == Keys.Enter) Colar();
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int passo = e.KeyCode == Keys.Down ? 1 : -1, n = lista.SelectedIndex + passo;
                while (n >= 0 && n < lista.Items.Count && lista.Items[n] is string) n += passo;
                if (n >= 0 && n < lista.Items.Count) lista.SelectedIndex = n;
                if (lista.SelectedIndex == 1) lista.TopIndex = 0;
            }
            else if (e.KeyCode == Keys.Tab)
            {
                int total = Filtros.Length;
                filtro = (filtro + (e.Shift ? total - 1 : 1)) % total;
                Atualizar();
            }
            else if (e.Control && e.KeyCode == Keys.P) Fixar();
            else if (e.Control && e.KeyCode == Keys.Delete) Apagar();
            else if (e.Control && e.KeyCode == Keys.K) MostrarAcoes();
            else if (e.Control && e.KeyCode == Keys.C && busca.SelectionLength == 0) Colar(false);
            else usada = false;
            if (usada) { e.Handled = true; e.SuppressKeyPress = true; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if ((k & Keys.KeyCode) == Keys.Tab) { Teclas(this, new KeyEventArgs(k)); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!sair && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Esconder(); }
            base.OnFormClosing(e);
        }

        public void Atualizar()
        {
            string q = busca.Text.Trim();
            var sel = Atual;
            var nomes = Filtros;
            if (filtro >= nomes.Length) filtro = 0;  // a coleção ficou vazia
            string colecao = filtro >= TiposFiltro.Length ? nomes[filtro] : null;
            var itens = hist.Itens
                .Where(i => colecao != null ? i.Colecao == colecao
                    : filtro == 0 || i.Tipo == new[] { Tipo.Texto, Tipo.Texto, Tipo.Link, Tipo.Imagem, Tipo.Cor, Tipo.Arquivo, Tipo.Svg }[filtro])
                .Where(i => q.Length == 0 || i.Texto.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || i.Origem.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderByDescending(i => i.Fixado).ThenBy(i => i.Colecao).ThenByDescending(i => i.Quando).ToArray();
            var linhas = new List<object>();
            string grupo = null;
            foreach (var i in itens)
            {
                string g = i.Colecao != "" ? i.Colecao : i.Fixado ? "Fixados" : i.Quando.Date == DateTime.Today ? "Hoje"
                    : i.Quando.Date == DateTime.Today.AddDays(-1) ? "Ontem" : "Anteriores";
                if (g != grupo) { linhas.Add(g); grupo = g; }
                linhas.Add(i);
            }
            lista.BeginUpdate();
            lista.Items.Clear();
            lista.Items.AddRange(linhas.ToArray());
            lista.EndUpdate();
            if (itens.Length > 0) lista.SelectedIndex = linhas.IndexOf(sel != null && itens.Contains(sel) ? sel : itens[0]);
            botaoTipo.Invalidate(); previa.Invalidate(); rodape.Invalidate();
            Olhar();
        }

        void Avisar(string texto) { aviso = texto; rodape.Invalidate(); }

        // ---------- desenho ----------
        static string UmaLinha(Item i)
        {
            if (i.Tipo == Tipo.Imagem) return "Imagem " + i.Texto;
            if (i.Tipo == Tipo.Svg) return ("SVG " + Svg.Medidas(i.Texto)).Trim();
            if (i.Tipo == Tipo.Arquivo)
            {
                var p = i.Texto.Split('\n');
                return Path.GetFileName(p[0]) + (p.Length > 1 ? "  +" + (p.Length - 1) : "");
            }
            var t = i.Texto.Length > 120 ? i.Texto.Substring(0, 120) : i.Texto;
            return t.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
        }

        // Desenho com uma placa atrás, clara ou escura, conforme as cores do SVG. null se não der para desenhar.
        Image CarregarSvg(Item i, int maxL, int maxA)
        {
            int borda = Math.Max(2, Math.Min(maxL, maxA) / 12);
            using (var desenho = Svg.Desenhar(i.Texto, maxL - 2 * borda, maxA - 2 * borda))
            {
                if (desenho == null) return null;
                var r = new Bitmap(maxL, maxA);
                using (var g = Graphics.FromImage(r))
                {
                    Caixa(g, Svg.PedeFundoClaro(desenho) ? Color.FromArgb(240, 237, 248) : Tecla, new Rectangle(0, 0, maxL - 1, maxA - 1), Math.Min(S(12), maxA / 4));
                    g.DrawImage(desenho, (maxL - desenho.Width) / 2, (maxA - desenho.Height) / 2, desenho.Width, desenho.Height);
                }
                return r;
            }
        }

        Image Carregar(Item i, int maxL, int maxA)
        {
            if (i.Tipo == Tipo.Svg) return CarregarSvg(i, maxL, maxA);
            var b = hist.Imagem(i);
            if (b == null) return null;
            using (var original = Image.FromStream(new MemoryStream(b)))
            {
                float f = Math.Min(1f, Math.Min((float)maxL / original.Width, (float)maxA / original.Height));
                var r = new Bitmap(Math.Max(1, (int)(original.Width * f)), Math.Max(1, (int)(original.Height * f)));
                using (var g = Graphics.FromImage(r)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(original, 0, 0, r.Width, r.Height); }
                return r;
            }
        }

        static void Escrever(Graphics g, string s, Font f, Color c, Rectangle r, bool quebra)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                if (!quebra) { sf.FormatFlags = StringFormatFlags.NoWrap; sf.LineAlignment = StringAlignment.Center; }
                g.DrawString(s, f, b, r, sf);
            }
        }

        void DesenharItem(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lista.Items.Count) return;
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var linha = new Rectangle(e.Bounds.X, e.Bounds.Y, moldura.Width, e.Bounds.Height);
            using (var b = new SolidBrush(Fundo)) g.FillRectangle(b, e.Bounds);
            var grupo = lista.Items[e.Index] as string;
            if (grupo != null)
            {
                Escrever(g, grupo, negrito, Fraco, new Rectangle(linha.X + S(8), linha.Y + S(4), linha.Width, linha.Height - S(4)), false);
                return;
            }
            var i = (Item)lista.Items[e.Index];
            if ((e.State & DrawItemState.Selected) != 0) Caixa(g, Selecao, Rectangle.Inflate(linha, -1, -1), S(8));
            var q = new Rectangle(linha.X + S(8), linha.Y + S(8), S(24), S(24));
            Color cor;
            Image mini = null;
            int ordem = marcados.IndexOf(i);
            if (ordem >= 0)
            {
                Caixa(g, Lilas, q, S(6));
                using (var b = new SolidBrush(Fundo))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString((ordem + 1).ToString(), negrito, b, q, sf);
            }
            else if ((i.Tipo == Tipo.Imagem || i.Tipo == Tipo.Svg) && !miniaturas.TryGetValue(i.Id, out mini))
            {
                miniaturas[i.Id] = mini = Carregar(i, q.Width, q.Height);  // null também: não tentar de novo a cada desenho
            }
            if (ordem >= 0) { }
            else if (mini != null) g.DrawImage(mini, q.X + (q.Width - mini.Width) / 2, q.Y + (q.Height - mini.Height) / 2);
            else if (i.Tipo == Tipo.Cor && Classificador.TentarCor(i.Texto, out cor))
            {
                Caixa(g, cor, q, S(6));
            }
            else
            {
                Caixa(g, Tecla, q, S(6));
                string simbolo = i.Tipo == Tipo.Svg ? "</>" : i.Tipo == Tipo.Link ? "↗" : i.Tipo == Tipo.Arquivo ? "▤" : "Aa";
                Escrever(g, simbolo, pequena, i.Tipo == Tipo.Link ? Lilas : Fraco, new Rectangle(q.X + S(3), q.Y, q.Width, q.Height), false);
            }
            Escrever(g, UmaLinha(i), Font, Claro, new Rectangle(q.Right + S(10), linha.Y, linha.Right - q.Right - S(18), linha.Height), false);
        }

        void DesenharPrevia(object s, PaintEventArgs e)
        {
            var i = Atual;
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int m = S(18), largura = previa.Width - 2 * m;
            if (i == null)
            {
                Personagem.Desenhar(g, new RectangleF((previa.Width - S(112)) / 2, S(96), S(112), S(112)), PoseNaJanela());
                string t = busca.Text != "" ? "Procurei e não achei nada com isso." : "Nada por aqui ainda. Copie alguma coisa.";
                using (var b = new SolidBrush(Fraco))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    g.DrawString(t, Font, b, new RectangleF(m, S(236), largura, S(40)), sf);
                return;
            }

            var info = new List<string[]> { new[] { "Tipo", i.Tipo == Tipo.Svg ? "SVG" : i.Tipo.ToString() } };
            Color cor = Color.Empty;
            if (i.Tipo == Tipo.Imagem) { info.Add(new[] { "Dimensões", i.Texto }); info.Add(new[] { "Tamanho guardado", Math.Max(1, i.Bytes / 1024) + " KB" }); }
            else if (i.Tipo == Tipo.Cor && Classificador.TentarCor(i.Texto, out cor))
            {
                info.Add(new[] { "HEX", "#" + cor.R.ToString("X2") + cor.G.ToString("X2") + cor.B.ToString("X2") });
                info.Add(new[] { "RGB", cor.R + ", " + cor.G + ", " + cor.B });
            }
            else if (i.Tipo == Tipo.Arquivo) info.Add(new[] { "Arquivos", i.Texto.Split('\n').Length.ToString() });
            else if (i.Tipo == Tipo.Svg)
            {
                if (Svg.Medidas(i.Texto) != "") info.Add(new[] { "Dimensões", Svg.Medidas(i.Texto) });
                info.Add(new[] { "Tamanho", (i.Bytes / 1024.0).ToString("0.0") + " KB" });
            }
            else info.Add(new[] { "Caracteres", i.Texto.Length.ToString() });
            if (i.Origem != "") info.Add(new[] { "Veio de", i.Origem.Length > 40 ? i.Origem.Substring(0, 40) : i.Origem });
            if (i.Colecao != "") info.Add(new[] { "Coleção", i.Colecao });
            info.Add(new[] { "Copiado em", i.Quando.ToString("dd/MM 'às' HH:mm") });

            int topoInfo = previa.Height - S(34) - info.Count * S(24);
            var area = new Rectangle(m, m, largura, topoInfo - m - S(12));
            if ((i.Tipo == Tipo.Imagem || i.Tipo == Tipo.Svg) && grandeId != i.Id)
            {
                if (grande != null) grande.Dispose();
                grande = Carregar(i, area.Width, area.Height);
                grandeId = i.Id;
            }
            if ((i.Tipo == Tipo.Imagem || i.Tipo == Tipo.Svg) && grande != null)
                g.DrawImage(grande, area.X + (area.Width - grande.Width) / 2, area.Y + (area.Height - grande.Height) / 2);
            else if (i.Tipo == Tipo.Imagem) { }
            else if (i.Tipo == Tipo.Cor && cor != Color.Empty)
            {
                int lado = Math.Min(S(150), area.Height - S(40));
                Caixa(g, cor, new Rectangle(area.X + (area.Width - lado) / 2, area.Y + (area.Height - lado - S(30)) / 2, lado, lado), S(20));
                var t = i.Texto.Trim();
                int w = (int)g.MeasureString(t, mono).Width + S(4);
                Escrever(g, t, mono, Claro, new Rectangle(area.X + (area.Width - w) / 2, area.Bottom - S(30), w, S(24)), false);
            }
            else
            {
                string t = i.Texto.Length > 3000 ? i.Texto.Substring(0, 3000) : i.Texto;
                Escrever(g, t, mono, i.Tipo == Tipo.Link ? Lilas : Claro, area, true);
            }

            using (var p = new Pen(Linha))
            {
                g.DrawLine(p, 0, topoInfo, previa.Width, topoInfo);
                Escrever(g, "Informações", negrito, Fraco, new Rectangle(m, topoInfo + S(6), largura, S(22)), false);
                int y = topoInfo + S(30);
                foreach (var par in info)
                {
                    Escrever(g, par[0], pequena, Fraco, new Rectangle(m, y, S(160), S(22)), false);
                    int w = (int)g.MeasureString(par[1], pequena).Width + S(4);
                    Escrever(g, par[1], pequena, Claro, new Rectangle(previa.Width - m - w, y, w, S(22)), false);
                    y += S(24);
                }
            }
        }

        void DesenharRodape(object s, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int h = rodape.Height;
            Personagem.Desenhar(g, new RectangleF(S(11), S(5), S(29), S(29)), PoseNaJanela());
            string texto = aviso ?? (marcados.Count > 0 ? marcados.Count + (marcados.Count == 1 ? " marcado" : " marcados") + ". Enter cola juntos, Esc desmarca"
                : pausado ? "Captura pausada" : "Histórico da área de transferência");
            Escrever(g, texto, pequena, marcados.Count > 0 || aviso != null ? Lilas : Fraco, new Rectangle(S(46), 0, S(450), h), false);
            Atalho(g, "Colar", new[] { "Enter" }, rodape.Width - S(244));
            Atalho(g, "Ações", new[] { "Ctrl", "K" }, rodape.Width - S(122));
        }

        void Atalho(Graphics g, string nome, string[] teclas, int x)
        {
            Escrever(g, nome, negrito, Claro, new Rectangle(x, 0, S(46), rodape.Height), false);
            x += S(46);
            foreach (var t in teclas)
            {
                int w = t.Length > 1 ? S(12) + t.Length * S(6) : S(22);
                Caixa(g, Tecla, new Rectangle(x, S(9), w, S(22)), S(5));
                Escrever(g, t, pequena, Fraco, new Rectangle(x + S(4), S(9), w, S(22)), false);
                x += w + S(4);
            }
        }

        // ---------- sistema ----------
        static Icon Icone()
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }

        static bool IniciaComWindows()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(ChaveRun)) return k != null && k.GetValue(Nome) != null;
        }

        static void DefinirInicio(bool ligar)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveRun))
                if (ligar) k.SetValue(Nome, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(Nome, false);
        }

        public void Demonstrar(int selecionado)
        {
            if (selecionado < 0) { copiado.Mostrar(Humor.Sigiloso, "Não vi nada!", "Conteúdo protegido, não guardei", Color.White); return; }
            Show();
            Atualizar();
            if (selecionado == 90) { busca.Text = "xyz"; return; }
            if (selecionado == 91) { foreach (var i in hist.Itens.Where(x => x.Tipo != Tipo.Imagem).Take(3)) marcados.Add(i); lista.SelectedIndex = 3; return; }
            if (selecionado == 92) { lista.SelectedIndex = 6; MostrarAcoes(); ((ToolStripMenuItem)acoes.Items[4]).ShowDropDown(); return; }
            lista.SelectedIndex = selecionado;
        }
    }

    // Cores dos menus, iguais às da janela.
    class Tema : ToolStripProfessionalRenderer
    {
        static readonly Tema unico = new Tema();

        public static void Aplicar(ToolStripDropDown m, bool comMarcas = false)
        {
            m.Renderer = unico;
            m.BackColor = Janela.Tecla;
            m.ForeColor = Janela.Claro;
            var d = m as ToolStripDropDownMenu;
            if (d != null) d.ShowImageMargin = comMarcas;
            foreach (var i in m.Items.OfType<ToolStripMenuItem>()) if (i.HasDropDownItems) Aplicar(i.DropDown);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Janela.Tecla)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var p = new Pen(Janela.Linha)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using (var b = new SolidBrush(e.Item.Selected ? Janela.Selecao : Janela.Tecla)) e.Graphics.FillRectangle(b, 2, 0, e.Item.Width - 4, e.Item.Height);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Janela.Linha)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            using (var b = new SolidBrush(Janela.Lilas)) e.Graphics.DrawString("✓", e.Item.Font, b, e.ImageRectangle.X, e.ImageRectangle.Y - 1);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Janela.Fraco; base.OnRenderArrow(e); }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Janela.Claro; base.OnRenderItemText(e); }
    }

    // Janelinha com um campo de texto.
    class Pergunta : Form
    {
        readonly TextBox campo = new TextBox();
        public string Resposta { get { return campo.Text.Trim(); } }

        public Pergunta(string titulo, float escala)
        {
            Func<int, int> S = v => (int)(v * escala);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Janela.Tecla;
            ForeColor = Janela.Claro;
            Font = new Font("Segoe UI", 10f);
            ClientSize = new Size(S(320), S(96));
            var rotulo = new Label { Text = titulo + "  (Enter salva, Esc cancela)", ForeColor = Janela.Fraco, AutoSize = false };
            rotulo.SetBounds(S(16), S(14), S(290), S(24));
            campo.SetBounds(S(16), S(46), S(288), S(28));
            campo.MaxLength = 30;
            campo.BorderStyle = BorderStyle.FixedSingle;
            campo.BackColor = Janela.Fundo;
            campo.ForeColor = Janela.Claro;
            Controls.AddRange(new Control[] { rotulo, campo });
            Shown += (s, e) => campo.Focus();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && Resposta != "") DialogResult = DialogResult.OK;
                else if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
                else return;
                e.Handled = e.SuppressKeyPress = true;
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var p = new Pen(Janela.Lilas)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    // Congela a tela numa foto e deixa escolher um ponto com uma lupa.
    class ContaGotas : Form
    {
        readonly Bitmap foto;
        readonly float escala;
        readonly Font letra = new Font("Consolas", 11f, FontStyle.Bold);
        Point aqui;
        Rectangle antes;
        public string Hex { get; private set; }

        public ContaGotas(float escala)
        {
            this.escala = escala;
            var tudo = SystemInformation.VirtualScreen;
            foto = new Bitmap(tudo.Width, tudo.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(foto)) g.CopyFromScreen(tudo.Location, Point.Empty, tudo.Size);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = tudo;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            aqui = PointToClient(Cursor.Position);
            Shown += (s, e) => { Bounds = tudo; Activate(); if (Win.Real) Win.SetForegroundWindow(Handle); Mover(PointToClient(Cursor.Position)); };
        }

        Color Cor { get { return foto.GetPixel(Math.Max(0, Math.Min(foto.Width - 1, aqui.X)), Math.Max(0, Math.Min(foto.Height - 1, aqui.Y))); } }

        static string Nome(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        Rectangle Lupa()
        {
            int l = (int)(132 * escala), a = l + (int)(34 * escala), d = (int)(22 * escala);
            int x = aqui.X + d + l > Width ? aqui.X - d - l : aqui.X + d;
            int y = aqui.Y + d + a > Height ? aqui.Y - d - a : aqui.Y + d;
            return new Rectangle(x, y, l, a);
        }

        void Mover(Point p)
        {
            aqui = p;
            var agora = Rectangle.Inflate(Lupa(), 3, 3);
            Invalidate(antes);
            Invalidate(agora);
            antes = agora;
        }

        protected override void OnMouseMove(MouseEventArgs e) { Mover(e.Location); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { DialogResult = DialogResult.Cancel; return; }
            aqui = e.Location;
            Hex = Nome(Cor);
            DialogResult = DialogResult.OK;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            // setas andam um pixel; Enter escolhe
            int dx = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0, dy = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : 0;
            if (dx != 0 || dy != 0) Cursor.Position = new Point(Cursor.Position.X + dx, Cursor.Position.Y + dy);
            if (e.KeyCode == Keys.Enter) { Hex = Nome(Cor); DialogResult = DialogResult.OK; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.DrawImage(foto, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            var r = Lupa();
            const int n = 11;  // pixels por lado na lupa
            using (var b = new SolidBrush(Janela.Fundo)) g.FillRectangle(b, r);
            float t = r.Width / (float)n;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int px = aqui.X + x - n / 2, py = aqui.Y + y - n / 2;
                    if (px < 0 || py < 0 || px >= foto.Width || py >= foto.Height) continue;
                    using (var b = new SolidBrush(foto.GetPixel(px, py))) g.FillRectangle(b, r.X + x * t, r.Y + y * t, t + 1, t + 1);
                }
            float c = n / 2 * t;
            g.DrawRectangle(Pens.Black, r.X + c - 1, r.Y + c - 1, t + 2, t + 2);
            g.DrawRectangle(Pens.White, r.X + c, r.Y + c, t, t);
            using (var b = new SolidBrush(Janela.Fundo)) g.FillRectangle(b, r.X, r.Y + r.Width, r.Width, r.Height - r.Width);
            using (var b = new SolidBrush(Janela.Claro))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(Nome(Cor), letra, b, new RectangleF(r.X, r.Y + r.Width, r.Width, r.Height - r.Width), sf);
            using (var p = new Pen(Janela.Lilas, 2)) g.DrawRectangle(p, r);
        }

        protected override void Dispose(bool tudo)
        {
            if (tudo) { foto.Dispose(); letra.Dispose(); }
            base.Dispose(tudo);
        }
    }

    // Confirmação no rodapé da tela. Não rouba o foco nem intercepta cliques.
    class Aviso : Form
    {
        readonly System.Windows.Forms.Timer relogio = new System.Windows.Forms.Timer { Interval = 30 };
        readonly float escala;
        readonly Font forte = new Font("Segoe UI", 10f, FontStyle.Bold), fina = new Font("Segoe UI", 8.5f);
        string titulo = "", detalhe = "";
        DateTime inicio;
        Humor humor;
        Color cor;
        bool tarde;
        int dura;

        int S(int v) { return (int)(v * escala); }

        public Aviso(float escala)
        {
            this.escala = escala;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Janela.Fundo;
            ClientSize = new Size(S(300), S(62));
            var p = new GraphicsPath();
            int d = S(28);
            p.AddArc(0, 0, d, d, 180, 90); p.AddArc(Width - d, 0, d, d, 270, 90);
            p.AddArc(Width - d, Height - d, d, d, 0, 90); p.AddArc(0, Height - d, d, d, 90, 90);
            p.CloseFigure();
            Region = new Region(p);
            relogio.Tick += (s, e) =>
            {
                double ms = (DateTime.Now - inicio).TotalMilliseconds;
                if (ms > dura) { relogio.Stop(); Hide(); return; }
                if (ms > dura - 300) Opacity = (dura - ms) / 300;
                Invalidate(new Rectangle(0, 0, S(60), Height));
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var c = base.CreateParams;
                c.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x20;  // sem foco, fora do Alt+Tab, no topo, clique atravessa
                return c;
            }
        }

        public void Mostrar(Humor h, string t, string d, Color c)
        {
            titulo = t; detalhe = d; inicio = DateTime.Now;
            humor = h; cor = c; tarde = Personagem.Tarde(inicio);
            dura = h == Humor.Colou ? 1200 : h == Humor.Copiou ? 1600 : 2300;
            var tela = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(tela.X + (tela.Width - Width) / 2, tela.Bottom - Height - S(24));
            Opacity = 1;
            Show();
            Invalidate();
            relogio.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Personagem.Desenhar(g, new RectangleF(S(11), S(11), S(41), S(41)), Personagem.Posar(humor, (DateTime.Now - inicio).TotalMilliseconds, cor, tarde));
            using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            {
                using (var b = new SolidBrush(Janela.Lilas)) g.DrawString(titulo, forte, b, new RectangleF(S(62), S(11), Width - S(74), S(22)), sf);
                using (var b = new SolidBrush(Janela.Fraco)) g.DrawString(detalhe, fina, b, new RectangleF(S(62), S(33), Width - S(74), S(20)), sf);
            }
        }
    }

    static class Programa
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (Win.Real) Win.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "--demo") { Demo(args); return; }
            bool novo;
            using (new Mutex(true, "Colinha-unica", out novo))
            {
                if (!novo) { MessageBox.Show("A Colinha já está aberta. Procure o ícone perto do relógio.", "Colinha"); return; }
                var pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Colinha");
                var j = new Janela(new Historico(pasta));
                j.Iniciar();
                Application.Run();
            }
        }

        // Janela com exemplos, sem gravar nada nem ler a área de transferência.
        static void Demo(string[] args)
        {
            var h = new Historico(null);
            h.AdicionarTexto("C:\\Users\\voce\\Documents\\relatorio.pdf", Tipo.Arquivo);
            h.AdicionarTexto("Reunião remarcada para quinta às 15h.", Tipo.Texto);
            h.AdicionarTexto("https://github.com/exemplo/projeto", Tipo.Link, "Google Chrome");
            using (var b = new Bitmap(640, 400))
            using (var ms = new MemoryStream())
            {
                using (var g = Graphics.FromImage(b))
                using (var l = new LinearGradientBrush(new Rectangle(0, 0, 640, 400), Color.Orange, Color.Purple, 35f)) g.FillRectangle(l, 0, 0, 640, 400);
                b.Save(ms, ImageFormat.Png);
                h.AdicionarImagem(ms.ToArray(), 640, 400);
            }
            h.AdicionarTexto("#3A86FF", Tipo.Cor, "Figma");
            h.AdicionarTexto("Oi! Segue a proposta com os ajustes que combinamos.", Tipo.Texto, "Bloco de Notas");
            h.Colecionar(h.Itens[0], "Trabalho");
            if (args.Length > 2) foreach (var f in Directory.GetFiles(args[2], "*.svg").OrderByDescending(x => x)) { var s = File.ReadAllText(f); h.AdicionarTexto(s, Classificador.DeTexto(s), "Figma"); }
            var j = new Janela(h);
            j.Demonstrar(args.Length > 1 ? int.Parse(args[1]) : 0);
            Application.Run(j);
        }
    }
}
