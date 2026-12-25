# AGENTS.md

Инструкции для агентов, которые меняют TeklaDrawer.

## Архитектура

| Проект | TFM | Назначение |
| --- | --- | --- |
| `src/TeklaDrawer.Core` | `netstandard2.0` | Модели, `DrawingPlanner`, `UnitOfWork`, ГОСТ 2.302, JSON-фикстуры |
| `src/TeklaDrawer.Tekla` | `net48` | Тонкий адаптер Tekla Structures 2020: `IGeometryRepository`, `IDrawingWriter`, экспорт `ViewGeometry` |
| `src/TeklaDrawer.App` | `net48` WinForms | UI: `Program`, `Theme`, `MainForm` |
| `tests/TeklaDrawer.Core.Tests` | `net8.0` xUnit | Тесты ядра |

`TeklaDrawer.Core` не ссылается на Tekla и WinForms.

Правила планировщика читаются из JSON-пресетов (`presets/kmd-beam-v1.json`). Спецификация v1 — в `SPEC.md`.

## Команды

Linux / CI (обязательный зелёный контур):

```bash
dotnet test tests/TeklaDrawer.Core.Tests
```

Windows + Tekla 2020:

```bat
dotnet build TeklaDrawer.sln -c Release /p:TeklaDir="C:\Program Files\Tekla Structures\2020.0\nt\bin\plugins"
```

`TeklaDir` по умолчанию указывает на каталог плагинов Tekla 2020. Завершающий слэш необязателен. DLL из этого каталога в git не класть.

## Граница Linux и Windows

- На Linux меняйте и проверяйте только Core, тесты, пресеты и документы.
- `TeklaDrawer.Tekla` и `TeklaDrawer.App` компилируются на Windows, где есть Tekla Open API.
- Живые чертежи и съём фикстур (`ViewGeometryExporter`) выполняются в Tekla 2020.
- Захваченный `ViewGeometry` сохраняйте JSON-ом и прогоняйте через `DrawingPlanner` на Linux.
- Реальные экспорты 12КМ2 (`n3.json`, `p4.json`, `g9.json`) лежат в `tests/TeklaDrawer.Core.Tests/Fixtures/12KM2/` и читаются через `Km2ExportLoader`.

## Соглашения

- Планировщик остаётся чистой функцией: вход — геометрия и правила, выход — `DrawingPlan`.
- Размеры v1 — только цепочки (A/B/C). Ординатные размеры от нуля не добавлять, пока спецификация не изменится.
- Масштаб выбирать только из ряда ГОСТ 2.302. Для балок держать целевой масштаб `1:10`, пока владелец не задал иной.
- Если вид не помещается: сначала усечение, затем увеличение формата листа, и только потом меньший масштаб.
- Усечение вида включать только если вид не помещается на выбранный формат при выбранном масштабе.
- Марки отверстий: `N отв. Ø…`. Марки сварки в v1 не ставить.
- `UnitOfWork`: операции записи ставятся в очередь через `Enqueue` / `Writer`, `Commit` выполняет очередь и `IDrawingWriter.Commit`, `Rollback` очередь сбрасывает.
- Новый код ядра сопровождайте тестом в `TeklaDrawer.Core.Tests`.
- Перед завершением работы: `dotnet test tests/TeklaDrawer.Core.Tests`.
