# Nova3D v0.5.0

A distribuição v0.5.0 usa pacotes locais/anexos da GitHub Release; a publicação
no nuget.org foi adiada. A 0.5.0 preenche as lacunas encontradas pelo jogo-âncora
Tracer Coast: instancing de modelos glTF estáticos, partículas e passe
transparente, névoa, color grading e tone mapping, IBL, parâmetros de água e
áudio. Jogos já gerados precisam atualizar as próprias cópias de shaders.
Veja a [compatibilidade e migração](Docs/compatibility-0.5.md) e o
[checklist de release](Docs/RELEASE_0.5.0.md).

Toolkit 3D reutilizável para MonoGame, validado pelo CityBenchmark.

Inclui PBR, CSM, instancing, LOD, terrain, vegetação, streaming, água, post-FX,
importação glTF/GLB, asset management, shader hot reload, debug e profiling.

Documentação: [índice por tarefa](Docs/README.md) ·
[primeiro projeto](Docs/getting-started.md) ·
[skill para agentes](Docs/agent-skill.md) ·
[guia para IA](Docs/AI_GUIDE.md) ·
[troubleshooting](Docs/troubleshooting.md)

## Requisitos

- .NET 8 SDK ou superior;
- backend suportado pelo MonoGame DesktopGL.

## Instalar o template local

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\eng\install-template.ps1
```

O `Bypass` vale apenas para esse processo e não altera permanentemente a
política de execução do Windows.

O instalador empacota `Nova3D`, os módulos opcionais e `Nova3D.Templates`,
registra o feed local e instala o template cujo short name é `nova3d`. Ele
habilita `dotnet new nova3d`; não instala a ferramenta de linha de comando.

## Instalar a CLI local

```powershell
.\eng\install-cli.ps1
```

O script empacota e instala `Nova3D.Cli` de forma local em
`artifacts/tools/nova3d-cli`. Execute-a com:

```powershell
.\artifacts\tools\nova3d-cli\nova3d.exe --version
```

Depois da publicação do pacote, a mesma ferramenta poderá ser instalada como
qualquer `dotnet tool`; consulte [Docs/cli.md](Docs/cli.md).

## Criar um jogo

```powershell
dotnet new nova3d -n MyGame
dotnet new nova3d -n MyPhysicsGame --physics
dotnet new nova3d -n MyUiGame --ui
dotnet new nova3d -n MyFullGame --physics --ui
cd MyGame
dotnet run
```

O projeto gerado abre uma cena 3D com câmera e cubo rotativo e fornece pastas
para modelos, texturas, áudio, shaders, Content e código do jogo.

Consulte o [guia de projeto](Docs/game-project-guide.md) para lifecycle,
ownership, áudio, configuração e geração de executável.

## Samples compiláveis

Consulte [Samples/README.md](Samples/README.md) para exemplos independentes de
renderização mínima, física, menus Gum e um vertical slice RollingBall.

O protocolo independente de validação por IA está em
[AI_GATE.md](AI_GATE.md).

## Executar o benchmark

```powershell
dotnet tool restore
dotnet run --project .\Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj -c Release
```

A cidade procedural inicia ativa. Assets opcionais colocados em
`LocalAssets/Models/validation` aparecem na galeria com `F4`; `LocalAssets/`
não é versionado. Consulte [ROADMAP.md](ROADMAP.md) para o objetivo e as
próximas fases, e [Docs/history](Docs/history/ROADMAP-0.1-0.3.md) para o
histórico dos gates.

## Estrutura do repositório

```text
Nova3D/                    biblioteca principal
Nova3D.Physics.Bepu/       módulo opcional de física
Nova3D.UI.Gum/             módulo opcional de UI
Nova3D.Cli/                ferramenta `dotnet tool`
Benchmarks/                hosts, cenários e validações de desempenho
Samples/                   exemplos pequenos e independentes
templates/                 template `dotnet new nova3d`
Docs/                      documentação orientada por tarefa
eng/                       scripts de build, validação e release
```
