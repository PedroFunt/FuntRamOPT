# RamOPT v1.1

Otimizador de memória RAM para Windows focado em baixo consumo de recursos, limpeza segura sem fechar aplicativos e proteção comportamental de jogos e áudio em execução.

Construído em C# (.NET Framework 4.x nativo do Windows, x64) usando APIs Win32, COM e do Kernel NT, sem dependências externas.

## Recursos

- **Perfis de Limpeza (`GAMER` / `BALANCED` / `DEEP`):**
  - **Smart Idle-Only Trim:** em jogos (ou perfil `GAMER`), limpa apenas processos realmente ociosos em segundo plano (`CPU < 1,5%` há mais de 45s), evitando *re-inflation* e micro-travamentos.
  - **Standby List real (`NtQuerySystemInformation`):** lê os buckets `P0..P7`, `Modified` e `Free+Zero` diretamente do Kernel NT e usa gatilho duplo estilo ISLC (`Free` baixo + `Standby` inflada) para purgar sob pressão real mantendo o *Working Set* do jogo intacto.
  - **Modo `DEEP`:** adiciona limpeza do *System File Cache* (fora de jogos) e combinação de páginas duplicadas.
- **Modo Gamer Comportamental (Event-Driven + Anti-Cheat Safe):**
  - Detecção orientada a eventos via `SetWinEventHook` + leitura nativa sem `OpenProcess` via `NtQuerySystemInformation(5)`.
  - Detecta jogos automaticamente via **VRAM dedicada real** (`D3DKMTQueryStatistics` filtrando segmentos `Aperture == 0` e múltiplos nós 3D), **árvore de launchers (`ParentPID`)** (Steam, Epic, Riot, Xbox, EA, Battle.net, CurseForge, etc.), **tela cheia/borderless real** (compatível com 1440p/4K, multi-monitor e UWP/Game Pass, ignorando overlays como NVIDIA Overlay e Wallpaper Engine) e perfil de CPU+RAM.
  - Mantém o jogo blindado na sessão mesmo após `Alt+Tab`, com painel discreto **`[SHIELD]`** para inspecionar ou dispensar falsos positivos com 1 clique.
- **Audio Shield (`Core Audio`):** detecta sob demanda na hora da limpeza processos emitindo áudio/chamadas ativas (Discord, Spotify, YouTube) e preserva sua memória automaticamente para evitar estalos ou cortes de voz.
- **Lista de Exceções (Whitelist):** permite marcar processos em execução ou adicionar executáveis por caminho exato para nunca terem a memória limpa.
- **Limpeza Automática:** por limite de RAM / pressão da Standby List (estilo ISLC) ou por temporizador configurável em **segundos** ou **minutos** (mínimo seguro: `10 seg` / `1 min`).
- **Iniciar com o Windows:** opção integrada via COM nativo (`Schedule.Service`) para iniciar automaticamente já na bandeja com privilégios elevados (sem popup de UAC, sem bloqueio na bateria e sem limite de 72h).
- **Interface Terminal & Bandeja:** monitoramento ao vivo (`USED / FREE / TOTAL / STDBY`), osciloscópio, ícone dinâmico escalado por DPI, self-trim automático ao minimizar e atalho global `Ctrl + Alt + R`.

## Uso via CLI

```cmd
RamOPT.exe --clean       # Executa limpeza silenciosa e encerra
RamOPT.exe --minimized   # Inicia minimizado na bandeja do sistema
```

## Compilação

Não requer Visual Studio nem SDK externo — utiliza o compilador `csc.exe` 64-bit nativo do Windows:

```cmd
build.bat
```

O executável `RamOPT.exe` será gerado na raiz do projeto.

## Requisitos

- Windows 10 ou Windows 11 (64-bit).
- Executar como **Administrador** para habilitar a purga da *Standby List* do Kernel NT (`[ROOT: KERNEL]`).

## Configurações

As preferências, exceções e não-jogos personalizados são salvos de forma atômica em:

```text
%APPDATA%\RamOPT\settings.ini
```

## Licença

Distribuído sob a licença [MIT](LICENSE).
