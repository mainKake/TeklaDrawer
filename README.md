# TeklaDrawer

Планировщик чертежей КМД для Tekla Structures 2020.

## Архитектура

- Models.cs — структуры данных
- DrawingPlanner.cs — чистый планировщик (без Tekla API)
- UnitOfWork.cs — единица работы
- TeklaAdapter.cs — адаптер Tekla API
- MainForm.cs — окно WinForms
- Program.cs — точка входа

## Сборка

```bat
build.bat
```

Требует Tekla Structures 2020 для работы с реальными чертежами.
