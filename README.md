# Colinha

Histórico da área de transferência para Windows, leve e em português.

![Janela da Colinha](docs/colinha.png)

## O que faz

- Guarda textos, links, imagens, cores, arquivos e SVGs, com prévia.
- Filtros por tipo, coleções e itens fixados.
- Junta vários itens, transforma texto e tem conta-gotas.
- Mostra de qual programa veio cada item.
- Um personagem reage quando você copia.

## Peso

Medido em um único PC, com cerca de 20 itens: app de uns 220 KB, 7 MB no Gerenciador de Tarefas quando parado
(36,5 MB de memória privada) e processador perto de 0%.
O histórico é limitado a 1000 itens, 30 dias e 50 MB (itens fixados não expiram).

## Privacidade

- O código não tem nenhuma função de rede: nada sai do seu computador.
- O histórico fica em `%LOCALAPPDATA%\Colinha`, comprimido e cifrado para o seu usuário do Windows (DPAPI).
- Cópias marcadas como sigilosas por gerenciadores de senhas não são guardadas.
  Senhas copiadas de programas que não fazem essa marcação **são** guardadas.
- Para capturar o atalho Win+V, o app pode instalar um gancho de teclado. Ele só troca a tecla V
  quando Win está pressionada e não registra o que você digita (veja `WinV` em `src/App.cs`).

## Como instalar

Ainda não há instalador nem versão assinada. Compile no seu PC:

1. Baixe o código (botão **Code > Download ZIP**) e extraia.
2. Abra `compilar.bat`. Ele usa o compilador do .NET Framework 4.x, que já vem no Windows 10 e 11.
3. Abra o `Colinha.exe` criado.

O `compilar.bat` ainda não foi testado em um Windows real. Se falhar, abra uma issue.

Por não ter assinatura digital, o antivírus ou o SmartScreen podem alertar. Não desative sua proteção:
confira o código antes e decida.

## Atalhos

| Atalho | Ação |
|---|---|
| Win+V (ou Ctrl+Shift+V) | Abrir |
| Enter | Colar |
| Ctrl+C | Copiar sem colar |
| Ctrl+K | Ações |
| Tab | Trocar o filtro |
| Ctrl+Espaço | Marcar itens para juntar |
| Ctrl+P | Fixar |
| Ctrl+Del | Apagar |
| Ctrl+G | Conta-gotas |

### Se abrir com Ctrl+Shift+V e você quiser Win+V

O Windows reserva o Win+V. Para liberar, rode no PowerShell e reinicie o PC
(se você já usa o valor `DisabledHotkeys`, acrescente o V a ele em vez de substituir):

```
reg add HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced /v DisabledHotkeys /t REG_EXPAND_SZ /d V /f
```

Para desfazer:

```
reg delete HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced /v DisabledHotkeys /f
```

## Licença

Código sob licença MIT. A arte do personagem não está incluída na licença.
