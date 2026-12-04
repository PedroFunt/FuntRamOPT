# RamOPT v1.0

Otimizador de memória RAM para Windows focado em baixo consumo de recursos, limpeza segura sem fechar aplicativos e proteção automática de jogos em execução.

Construído em C# (.NET Framework 4.x nativo do Windows) usando APIs Win32 e do Kernel NT, sem dependências externas.

## Recursos

- **Limpeza segura de memória:** reduz o *Working Set* de processos em segundo plano, purga a *Standby List* do Windows NT (em modo Administrador) e aciona a combinação de páginas duplicadas sem encerrar nenhum aplicativo.
- **Modo Gamer comportamental:** detecta jogos automaticamente via uso 3D/VRAM dedicada (`D3DKMTQueryStatistics`), tela cheia/borderless, perfil de CPU+RAM e pastas de jogos. Mantém o jogo blindado na sessão mesmo após `Alt+Tab` e usa purga de baixa prioridade na *Standby List* (`MemoryPurgeLowPriorityStandbyList`) para preservar o cache ativo do jogo.
- **Lista de Exceções (Whitelist):** permite marcar processos em execução ou adicionar qualquer `.exe` manualmente para nunca ter a memória limpa.
- **Limpeza Automática:**
  - Por limite de uso de RAM (padrão `> 80%`).
  - Por temporizador configurável em **segundos** ou **minutos** (mínimo seguro: `10 seg` / `1 min`).
- **Iniciar com o Windows:** opção integrada para iniciar automaticamente já minimizado na bandeja do sistema (cria tarefa agendada com privilégios elevados quando ativado como Administrador, sem popup de UAC no boot).
- **Interface terminal e bandeja do sistema:** monitoramento ao vivo (`USED / FREE / TOTAL / CACHE`), osciloscópio de histórico, ícone dinâmico com `%` de RAM, menu rápido na bandeja e atalho global `Ctrl + Alt + R`.

## Uso via CLI

```cmd
RamOPT.exe --clean       # Executa limpeza silenciosa e encerra
RamOPT.exe --minimized   # Inicia minimizado na bandeja do sistema
```

## Compilação

Não requer Visual Studio nem SDK externo — utiliza o compilador `csc.exe` nativo do Windows:

```cmd
build.bat
```

O executável `RamOPT.exe` será gerado na raiz do projeto.

## Requisitos

- Windows 10 ou Windows 11 (x64 recomendado).
- Executar como **Administrador** para habilitar a purga da *Standby List* do Kernel NT (`[ROOT: KERNEL]`).

## Configurações

As preferências e a lista de exceções são salvas em:

```text
%APPDATA%\RamOPT\settings.ini
```

## Licença

Distribuído sob a licença [MIT](LICENSE).
