# TeklaDrawer

Планировщик чертежей КМД для Tekla Structures 2020. Первая цель — балки.

Доменная логика живёт в `TeklaDrawer.Core` и собирается на Linux. Адаптер Tekla Open API и WinForms-приложение собираются на Windows с установленной Tekla Structures 2020.

## Структура

```
TeklaDrawer.sln
src/TeklaDrawer.Core/          netstandard2.0 — модели, планировщик, ГОСТ 2.302, JSON
src/TeklaDrawer.Tekla/         net48 — адаптер Tekla 2020 (`$(TeklaDir)`)
src/TeklaDrawer.App/           net48 WinForms — Program, Theme, MainForm
tests/TeklaDrawer.Core.Tests/  net8.0 xUnit
tests/TeklaDrawer.Core.Tests/Fixtures/12KM2/  реальные экспорты н.3, п.4, г.9
presets/kmd-beam-v1.json       файловый пресет правил
SPEC.md                        согласованная спецификация v1
AGENTS.md                      инструкции для агентов
```

## Сборка и тесты на Linux

Ядро и тесты не требуют Tekla:

```bash
dotnet test tests/TeklaDrawer.Core.Tests
```

Эквивалентно:

```bash
dotnet build tests/TeklaDrawer.Core.Tests/TeklaDrawer.Core.Tests.csproj
dotnet test tests/TeklaDrawer.Core.Tests/TeklaDrawer.Core.Tests.csproj --no-build
```

## Сборка на Windows

Нужны .NET SDK, .NET Framework 4.8 targeting pack и Tekla Structures 2020.

Путь к Open API задаётся свойством MSBuild `TeklaDir` (по умолчанию `C:\Program Files\Tekla Structures\2020.0\nt\bin\plugins`). Завершающий слэш необязателен: сборка нормализует путь.

```bat
dotnet build TeklaDrawer.sln -c Release /p:TeklaDir="C:\Program Files\Tekla Structures\2020.0\nt\bin\plugins"
```

Либо `build.bat`. Проприетарные DLL Tekla в репозиторий не коммитятся.

Запуск приложения: `src\TeklaDrawer.App\bin\Release\net48\TeklaDrawer.exe` при открытой Tekla Structures 2020. Сборка копирует нужные DLL Open API рядом с exe, поэтому каталог можно перенести, например на рабочий стол.

Основной сценарий: выберите балку или сборку в модели Tekla и нажмите **«Создать и образмерить чертёж»**. Приложение создаёт (или открывает уже существующий) сборочный чертёж, показывает его в Tekla и ставит размеры, марки отверстий и сечения по пресету `kmd-beam-v1`.

## Документы

- [SPEC.md](SPEC.md) — компоновка, размеры, марки, масштабы, усечение
- [AGENTS.md](AGENTS.md) — граница Linux / Windows и правила правок
