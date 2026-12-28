# Инструкции для агентов

## Формат и объём AGENTS.md

[AGENTS.md](AGENTS.md) в корне репозитория — единственные общие инструкции для всех агентов; отдельной копии для конкретного инструмента не ведётся.

- Файл загружается в каждую сессию, поэтому здесь — только правила, краткий каталог и команды. **Не превращай его в журнал изменений.** Подробности окна — в [FractalExplorerWPF/WINDOWS.md](FractalExplorerWPF/WINDOWS.md), подробности режима — в его документе `FractalExplorerWPF/<РЕЖИМ>.md`, группы проверок — в [FractalExplorerWPF/Verification/README.md](FractalExplorerWPF/Verification/README.md). Новый режим добавляет сюда не больше одной строки.

## Главный приоритет: только WPF

Актуальная и единственная активно развиваемая версия проекта — **WPF-версия** в каталоге `FractalExplorerWPF/`. Если пользователь не указал технологию или версию явно, считай, что задача относится к WPF: ищи, анализируй, изменяй, собирай и проверяй только её. При неоднозначном запросе выбирай WPF без уточнения и кратко указывай это допущение в результате.

## Расположение актуального проекта

- Решение: `FractalExplorerWPF/FractalExplorerWPF/FractalExplorerWPF.slnx`
- Проект: `FractalExplorerWPF/FractalExplorerWPF/FractalExplorerWPF/FractalExplorerWPF.csproj`
- Исходный код: `FractalExplorerWPF/FractalExplorerWPF/FractalExplorerWPF/`
- Точка входа и ресурсы приложения: `App.xaml`, `App.xaml.cs`; главное окно: `MainWindow.xaml`, `MainWindow.xaml.cs`

`net10.0-windows`, nullable reference types, implicit usings. Framework reference на `Microsoft.WindowsDesktop.App.WindowsForms` нужна для ограниченной совместимости с Windows API.

Единственная внешняя зависимость — NuGet-пакеты `Vortice.Direct3D11`, `Vortice.DXGI`, `Vortice.D3DCompiler` (обёртки Direct3D 11). Трёхмерные режимы и вычислительные шейдеры считаются на ГП (`Core/Rendering3D/`, общее устройство окна — `Direct3DDeviceHost.cs`); двумерные — на ЦП, кроме Тьюринга, LBM, Gray–Scott и уравнения Шрёдингера (ЦП или ГП) и Жюлиа с картой выбора C (ГП на малом зуме).

## Структура WPF-проекта

```text
FractalExplorerWPF/FractalExplorerWPF/FractalExplorerWPF/
├── App.xaml, App.xaml.cs          # запуск и ресурсы приложения
├── MainWindow.xaml, .xaml.cs      # каталог и главное окно
├── Views/                         # окна фракталов, редакторы и диалоги
├── Controls/                      # переиспользуемые WPF-контролы и панели режимов
├── Core/
│   ├── Math/                      # комплексная арифметика и парсеры выражений
│   ├── Rendering/                 # движки, рендереры и растровая инфраструктура
│   └── Rendering3D/               # GPU-рендер и вычислительные шейдеры (Direct3D 11)
├── Models/                        # модели UI, параметров, палитр и сохранений
├── Infrastructure/
│   ├── ColorPicking/              # выбор цвета и экранная пипетка
│   ├── Migrations/                # версии данных, миграции, перенос старой папки Saves
│   └── Serialization/             # JSON-конвертеры
│                                  # также хранилища, настройки, экспорт и сервисы
├── Theming/                       # темы, стили и их хранение
├── Assets/                        # иконки, превью и изображения
└── Properties/                    # настройки проекта и ресурсов
```

Границы ответственности:

- Разметка и визуальное состояние окон — `Views/` и XAML; общие элементы интерфейса и панели режимов — `Controls/`.
- Математика и вычислительный рендеринг не зависят от UI и относятся к `Core/`; расчёт кадра на видеокарте — к `Core/Rendering3D/`.
- DTO, состояния и параметры — `Models/`; сериализация, файловые хранилища, настройки и интеграция с ОС — `Infrastructure/`; оформление — `Theming/` и `Assets/`.

## Как добавлять и менять режимы

Не копируй соседний режим — встраивайся в общие механизмы:

- **Пункт каталога.** Новый режим получает дату первого рабочего внедрения в WPF в `Models/FractalCatalogHistory.cs` по стабильному ключу запуска (со временем и часовым поясом, чтобы режимы одного дня сортировались правильно). Переименование, исправления и обновление превью дату не меняют. Группа проверки `catalog` контролирует полноту дат.
- **Трёхмерный режим — пункт `Fractal3DKind` и класс-наследник `Fractal3DMode`** в `Models/Fractal3DModes/`, зарегистрированный в `Fractal3DCatalog.Modes`. Класс задаёт определение, стартовый вид (`ConfigureDefault`) и пресеты, признаки общих полей (`UsesIterations`, `UsesBailout`, `IsDensityVolume`, `IsGpuSimulation`), поля «Итерации» и «Степень», заголовок блока «Форма» (`ShapeHeader`), переназначенные источники цвета (`ReassignedColoring`), проверку параметров, описание в менеджере сохранений и слоты констант шейдера (`ShapeConstants`, бюджет полосы). Состояние — общий DTO `Fractal3DState`; формат JSON от классов режимов не зависит. Не добавляй новые списки `Kind is … or …` в окно, рендерер и менеджер сохранений. Правку общих механизмов сверяй группой `fractal3d-modes --record/--compare`.
- **Панель режима — отдельный контрол** в `Controls/` (как `HopfEditor`, `Lenia3DEditor`), а не разметка внутри `Views/Fractal3DWindow.xaml`.
- **Живое моделирование на ГП:** расчёт — наследник `Core/Rendering3D/GpuVolumeSimulation.cs` (слоты публикации, порции шагов, контрольные точки); превью — строка `GpuSimulationPreview` в `Fractal3DRenderer.Simulations.cs`; панель реализует `IFractal3DSimulationEditor` и создаёт `Controls/Fractal3DLiveSimulation.cs` (общий цикл шагов, подготовка, кисть, ошибки); класс режима — наследник `Models/Fractal3DModes/GpuSimulation3DMode.cs`; регистрация — `Fractal3DWindow.CreateSimulation`.
- **Шейдеры.** Любой новый GPU/3D-режим или вариант шейдера включай в общий дисковый кэш `Infrastructure/ShaderBytecodeCache.cs` через `AppPaths.ShaderCacheDirectory`. Ключ учитывает исходник, точку входа и профиль; при изменении флагов или способа компиляции повышай версию сигнатуры кэша. Вариант участвует в команде «Пересобрать шейдеры» на главной странице. Не храни байткод рядом с exe и не заводи отдельную папку кэша для фрактала. HLSL — файлы `Core/Rendering3D/Shaders/*.hlsl` (вложены в сборку, читает `ShaderSource.Load`). Варианты различаются только `#define`/`#if` (режим — `KIND_<имя>`, не номер) и явными местами `#include "@имя"`; текст шейдера заменами не правь. Объёмные режимы — ветви `VOLUME_KIND` в `Volume.hlsl`. Правку хранения или сборки шейдеров сверяй `shader-sources --compile "" --record/--compare` (байткод).
- **Стартовая окраска.** У поверхностных 3D-фракталов и IFS — «Материал»; ландшафты, аттракторы, симуляции, Хопф и аполлонова упаковка окрашиваются по своим данным. Стартовый вид задаёт `ConfigureDefault` класса режима (умолчание DTO `Fractal3DState` не трогать — по нему читаются старые JSON); при его изменении обновляй версию превью в `CatalogPreviewCache`.
- **Экран подготовки.** Каждый режим `Fractal3DWindow` до первого кадра показывает общий экран подготовки (`Fractal3DWindow.Preparation.cs`, `Controls/PreparationOverlay`; моделирования — через `Fractal3DLiveSimulation`), пустого холста быть не должно. Экран закрывает только показ актуального кадра; при ошибке — причина без бесконечного индикатора. Фазы ГП — `Fractal3DRenderStage`.
- **Математическая лаборатория** — пункт `MathematicalLaboratoryKind`, определение и стартовый вид в `Models/MathematicalLaboratoryModels.cs`, рисование — свой класс `Core/Rendering/Laboratories/<Имя>Laboratory.cs` на общем `LaboratoryCanvas`, вызов — из `MathematicalLaboratoryRenderer`. Правку общего холста сверяй `laboratory --record/--compare`.
- **Числовой ввод — обязательно через `Controls/NumericInput`.** Новые и изменяемые числовые поля регистрируй после заполнения начальных значений; задавай тип, диапазон и ограничения режима. Автопредпросмотр вызывает `Prepare`, явные построение/применение/сохранение — `CommitAll` до чтения параметров. На потере фокуса/Enter число ограничивается диапазоном, непарсящийся/неконечный ввод восстанавливает последнее корректное значение с объяснением у поля; промежуточный ввод не переписывается. Связанные границы проверяй вместе, неактивные параметры не должны блокировать активный расчёт. Масштаб и камера восстанавливаются через `appliedValue` из модели, не из округлённого текста. Сохраняй точность координат и `FloatExp`-зум до `1e1000`; формулы не исправляй догадкой. Контракт и подключение — [INPUT_VALIDATION.md](FractalExplorerWPF/INPUT_VALIDATION.md), проверка — `numeric-input`.
- **Документ режима.** Описание модели, параметров и ручной проверки — в `FractalExplorerWPF/<РЕЖИМ>.md`; окно — строка в каталоге ниже и раздел в `WINDOWS.md`.

## Каталог WPF-окон

В WPF нет классов `Form`: интерфейс состоит из `Window` и вложенных `UserControl`. Для окна `NameWindow` разметка — `Views/NameWindow.xaml`, логика — `Views/NameWindow.xaml.cs` (главное окно — в корне проекта). **Подробное описание каждого окна, его файлов и поведения — в [FractalExplorerWPF/WINDOWS.md](FractalExplorerWPF/WINDOWS.md).** При добавлении, удалении, переименовании или изменении назначения окна либо общего контрола обновляй строку здесь и раздел в `WINDOWS.md` в том же изменении (и список инструмента скриншотов — см. ниже).

### Исследовательские окна

| Окно | Назначение |
|---|---|
| `MainWindow` | Каталог режимов: разделы, избранное, недавние, «Трёхмерные», «Новые поступления»; сетка превью с постоянным PNG-кэшем (`Infrastructure/CatalogPreviewLoader.cs`, `CatalogPreviewCache.cs`), поиск (Ctrl+F), быстрый переключатель (Ctrl+K), настройки, облако. Пункты — `Models/FractalCatalog.cs`. |
| `ApollonianWindow` | Аполлонова прокладка окружностей. |
| `BasinExplorerWindow` | Одиннадцать режимов «Бассейны притяжения» (`BasinExplorerKind`): Мюллер, Лагерр, секущие, рациональные отображения и циклы, логистическое отображение, магнитный маятник и центры, градиентный спуск, комплексный поток, векторные поля. |
| `BuddhabrotWindow` | Буддаброт и Анти-Буддаброт. |
| `CollatzWindow` | Комплексный Коллатц, глубокий зум до 1e50. |
| `DlaWindow` | Двумерный DLA. |
| `DomainColoringWindow` | Раскраска комплексных функций с циклической палитрой аргумента. |
| `DynamicSystemWindow` | Ляпунов, Лоренц, Рёсслер, логистическое отображение, бифуркации, Хенон, Икэда, 2D-аттракторы, Спротт, Symmetric Icons (`SYMMETRIC_ICONS.md`), Popcorn (`POPCORN.md`), Hopalong (`HOPALONG.md`), Чириков и Заславский (`HAMILTONIAN_MAPS.md`, проверка `hamiltonian`). |
| `FlameWindow` | Fractal Flame. |
| `Fractal3DWindow` | 60 трёхмерных режимов (`Fractal3DKind`): поверхности по оценке расстояния, объёмы плотности, одиннадцать живых моделирований на ГП, включая LBM D3Q19 (`LBM3D.md`, проверка `lbm3d`), аналитические сцены. Общие камера и навигация (`Fractal3DWindow.Navigation.cs`), сохраняемые настройки качества, теней и управления (`Fractal3DPreferencesStore`), подготовка, палитры, сохранения, экспорт; рендер — `Core/Rendering3D/Fractal3DRenderer*.cs`. Документы режимов — `FractalExplorerWPF/*3D*.md`, `HOPF.md`, `KIFS.md`, `KLEINIAN3D.md`, `ANTOINE_NECKLACE.md`, `NEWTON3D.md`, `TERRAIN.md`, `ABC_FLOW.md`, `JERUSALEM_CUBE.md`, `TRICOMPLEX.md` (проверка `tricomplex`) и `JULIA_MATING.md` (проверка `julia-mating`). |
| `Fractal3DConstantPickerWindow` | Выбор константы C Жюлиабульба и горящего корабля 3D — Жюлиа на карте исходного фрактала. |
| `GrayScottWindow` | Gray–Scott 2D на ЦП/ГП с поиском узоров (`GRAY_SCOTT.md`). |
| `IfsWindow` | IFS Барнсли/Хейуэя. |
| `InverseCollatzTreeWindow` | Обратное дерево целочисленного Коллатца. |
| `LbmWindow`, `LbmAtlasWindow` | Гидродинамика LBM 2D на ЦП/ГП, D2Q9, препятствия, краситель и атлас параметров (`LBM.md`, проверки `lbm`, `lbm-gpu`). |
| `LSystemWindow` | L-системы и черепашья графика, генератор форм. |
| `MandelbrotWindow` | 61 режим семейства Мандельброта и 61 — Жюлиа, гибриды; глубокий зум до 1e1000 (`FOLDED_*.md`, `PERPENDICULAR_FRACTALS.md`, `JULIA_GPU.md`). |
| `MathematicalLaboratoryWindow` | Математические лаборатории (модульная арифметика, Паскаль, Рекаман, филлотаксис, мозаики, фрактал Раузи (`RAUZY.md`), складная мозаика спидронов (`SPIDRONS.md`, проверка `spidron`), спирали Дойла (`DOYLE_SPIRALS.md`, проверка `doyle`), суперформула Гилиса 2D (`SUPERFORMULA.md`, проверка `superformula`), критическая перколяция (`PERCOLATION.md`, панель `PercolationEditor`, проверка `percolation`), Вороной, узлы, Фурье, Хладни, бабочка Хофштадтера (`HOFSTADTER.md`), уравнение Шрёдингера 2D (`SCHRODINGER2D.md`, панель `SchrodingerEditor`, проверка `schrodinger2d`) и др.). |
| `McMullenWindow` | Семейство Макмаллена zᵖ + λ/zᑫ: Жюлиа, карта λ, орбиты, ловушки и палитры (`MCMULLEN.md`); проверка — `mcmullen`. |
| `NewtonPoolsWindow` | Бассейны Ньютона/Галлея/Хаусхолдера, глубокий зум до 1e1000. |
| `NovaWindow` | Семейство Nova, глубокий зум до 1e50. |
| `PhoenixWindow` | Семейство Phoenix, сверхглубокий зум до 1e1000; выбор C1/C2 в 2D и 3D-срезах (`PHOENIX.md`, `PhoenixParameterExplorerWindow`, `PhoenixParameterSliceView`), проверка `phoenix-slices`. |
| `SerpinskyWindow` | Треугольник Серпинского и игра хаоса. |
| `SandpileWindow` | Абелева песочная куча: две решётки, лавины, кисть и точное продолжение (`SANDPILE.md`). |
| `SnowCrystalWindow` | Снежные кристаллы Рейтера (`SNOW_CRYSTALS.md`). |
| `TranscendentalJuliaWindow` | Экспоненциальное и синусоидальное Жюлиа: динамические лучи, точки-прообразы, карта λ и орбит, палитры и сохранения (`TRANSCENDENTAL_JULIA.md`). |
| `TuringWindow` | Узоры Тьюринга 2D на ЦП/ГП (`TURING_PATTERNS.md`); объёмный вариант — режим `Fractal3DWindow`. |

Силовая укладка графов — `Fractal3DKind.ForceGraph`, панель `ForceGraphEditor`: единый выбор примера/своего графа, импорт/экспорт списка рёбер и GraphML (`Infrastructure/GraphFileFormats.cs`), анализ графа и окраска/размер по показателю (`Core/Graphs/GraphAnalysis.cs`), ForceAtlas2 и спектральная/круговая раскладки (`Core/Graphs/GraphLayouts.cs`), восемнадцать генераторов графов (`Core/Graphs/GraphGenerators.cs`), пошаговые алгоритмы BFS/DFS/остов/раскраска/паросочетание/мосты, Дейкстра/сильные компоненты/топологический порядок/поток (`Core/Graphs/GraphProcedures.cs`), ориентированные и взвешенные связи (`GraphEdgeStyle.cs`), группа вершин (`GraphMarking.cs`), вкладки панели (`ForceGraphEditor.Tabs.cs`), сети до 10 000 вершин, SNAP Facebook; орбитальная камера, Barnes–Hut, «Сияющая сеть», готовые композиции в сохранениях (`FORCE_GRAPH.md`, проверки `force-graph`, `force-graph-files`, `force-graph-analysis`, `force-graph-layouts`, `force-graph-generators`, `force-graph-algorithms`, `force-graph-directed`, `force-graph-selection`, `force-graph-navigation`, `force-graph-glow`, `force-graph-presets`, `force-graph-perf` в Release).

### Редакторы параметров и палитр

`JuliaParameterAtlasWindow` — атлас Re(C)/Im(C) всех вариантов Жюлиа в `MandelbrotWindow`, включая гибриды; пиктограмма сетки рядом со скрытием меню, применение C в исходное окно (`JULIA_PARAMETER_ATLAS.md`, проверка `julia-atlas`).

`PhoenixParameterAtlasWindow` — атлас динамических форм Phoenix 2D: любые две компоненты C₁/C₂ на осях, остальные фиксированы; общая оболочка с Жюлиа — `ParameterAtlasWindow` (`PHOENIX.md`, проверка `phoenix-atlas`).

`QuaternionJuliaAtlasWindow` и `QuaternionSliceEditor` — GPU-атлас C, координаты w и наклонов 4D-среза, проход по w кватернионного Жюлиа (`QUATERNION_JULIA.md`, проверки `quaternion-julia`, `quaternion-julia-atlas`).

`Phoenix3DAtlasWindow` и `Phoenix3DExplorer` — GPU-атлас шести компонент C₁/C₂ Phoenix 3D, локальные вариации и возврат констант (`PHOENIX3D.md`, проверка `phoenix3d`).

`JuliabulbAtlasWindow` — GPU-атлас компонент C и степени Жюлиабульба (`JULIABULB_ATLAS.md`, проверка `juliabulb-atlas`).

`MandelbulbAtlasWindow` и `MandelboxAtlasWindow` — GPU-атласы степени/итераций и параметров свёртки (`MANDEL_SHAPE_ATLASES.md`, проверки `mandelbulb-atlas`, `mandelbox-atlas`).

`BulbBoxHybridAtlasWindow` — GPU-атлас классического гибрида и выбранного этапа своей цепочки (`BULBBOX_HYBRID.md`, проверка `bulbbox-hybrid-atlas`).

`KifsAtlasWindow` — GPU-атлас масштаба, поворотов, смещений, размера и числа лучей KIFS (`KIFS.md`, проверка `kifs-atlas`).

`SierpinskiAtlasWindow` — GPU-атлас масштаба складывания и итераций тетраэдра (`SIERPINSKI_TETRAHEDRON.md`, проверка `sierpinski-atlas`).

`PeriodicSurfaceAtlasWindow` — GPU-атлас активных числовых параметров периодических поверхностей (`PERIODIC_SURFACES.md`, проверка `periodic-surface-atlas`).

`ImplicitSurfaceAtlasWindow` — GPU-атлас параметров применённой формулы F(x,y,z), уровня, области и среза (`IMPLICIT_SURFACES.md`, проверка `implicit-surface-atlas`).

`Newton3DAtlasWindow` — GPU-атлас w, релаксации, области, порога границы и отсечения Ньютона 3D (`NEWTON3D.md`, проверка `newton3d-atlas`).

`Lyapunov3DAtlasWindow` — GPU-атлас центров диапазонов A/B/C, начального x, уровня, полосы и среза Ляпунова 3D (`LYAPUNOV3D.md`, проверка `lyapunov3d-atlas`).

`TricomplexAtlasWindow` и `TricomplexEditor` — GPU-атлас пяти смещений и 28 углов поворота 8D (`TRICOMPLEX.md`, проверка `tricomplex`).

`KleinianAtlasWindow` — GPU-атлас радиуса сфер, размера деталей, утолщения и глубины групп Клейна (`KLEINIAN3D.md`, проверка `kleinian-atlas`).

`AntoineAtlasWindow` — GPU-атлас масштаба, толщины, наклона, чётного числа звеньев и поколения ожерелья Антуана (`ANTOINE_NECKLACE.md`, проверка `antoine-atlas`).

`TerrainAtlasWindow` — атлас шума, формы участка и эрозии ландшафта с сохранением основной сетки (`TERRAIN.md`, проверка `terrain-atlas`).

`BurningShipJuliaAtlasWindow` — GPU-атлас C и целой степени Жюлиа горящего корабля с фиксированной формулой (`BURNING_SHIP_JULIA_ATLAS.md`, проверка `burning-ship-julia-atlas`).

`BurningShipAtlasWindow` — GPU-атлас целой степени и итераций исходного горящего корабля 3D (`BURNING_SHIP_ATLAS.md`, проверка `burning-ship-atlas`).

`HopfAtlasWindow` — GPU-атлас семейства, шести поворотов 4D и выбранной ручной точки Хопфа с паузой на показанном кадре (`HOPF.md`, проверка `hopf-atlas`).

`HyperbolicHoneycombAtlasWindow` — GPU-атлас глубины, рёбер/граней, среза и положения наблюдателя гиперболических сот (`HYPERBOLIC_HONEYCOMBS.md`, проверка `hyperbolic-honeycomb-atlas`).

`AbcFlowAtlasWindow` — GPU-атлас коэффициентов, начальных точек, интегрирования и активных параметров отображения ABC-потока (`ABC_FLOW.md`, проверка `abc-flow-atlas`).

`CubeRuleAtlasWindow` — общий GPU-атлас именованных правил и поколений Менгера, Виксека и Кантора с сохранением истории редактора (`CUBE_RULES.md`, проверка `cube-rule-atlas`).

`ApollonianPackingAtlasWindow` и `ApollonianPackingEditor` — GPU-атлас поколений и именованных источников окраски аполлоновой упаковки сфер (`APOLLONIAN3D.md`, проверка `apollonian-packing-atlas`).

`Ifs3DAtlasWindow` — атлас матрицы, переносов и веса выбранного преобразования из `Ifs3DTransformEditorWindow`, с отменой и фиксацией через редактор (`IFS3D.md`, проверка `ifs3d-atlas`).

`Flame3DAtlasWindow` — атлас вариаций, силы, веса, смешивания цвета и переносов выбранного слоя из `Flame3DTransformEditorWindow` (`FLAME3D.md`, проверка `flame3d-atlas`).

`Attractor3DAtlasWindow` — атлас активных коэффициентов, шага RK4 и начальной точки семи странных аттракторов (`ATTRACTORS3D.md`, проверка `attractor3d-atlas`).

`Dla3DAtlasWindow` — атлас затравки, прилипания, потока и случайного числа DLA с паузой на показанной стадии (`DLA3D.md`, проверка `dla3d-atlas`).

`LSystem3DAtlasWindow` — атлас поколений, углов, толщины, сужения, шага и стадии построения с сохранением черновика правил (`LSYSTEM3D.md`, проверка `lsystem3d-atlas`).

`Buddhabrot4DAtlasWindow` — атлас четырёх проекций, шести 4D-поворотов, отбора орбит, RGB и активных тональных параметров (`BUDDHABROT4D.md`, проверка `buddhabrot4d-atlas`).

`Lichtenberg3DAtlasWindow` — атлас η, электродов, сетки и seed с независимым ростом и сохранением неизменённого снимка поля (`LICHTENBERG3D.md`, проверка `lichtenberg3d-atlas`).

`GrayScott3DAtlasWindow` — атлас F/K, диффузии и вида с общим начальным полем, одинаковым числом шагов и переносом точного результата (`GRAY_SCOTT3D.md`, проверка `gray-scott3d-atlas`).

`Turing3DAtlasWindow` — атлас активных параметров четырёх реакций, масштабов и вида с общим полем, точным переносом и возвратом (`TURING3D.md`, проверка `turing3d-atlas`).

`CahnHilliard3DAtlasWindow` — атлас κ, M, Δt, уровня, фазы и среза с общим полем, сохранением состава и точным переносом времени (`CAHN_HILLIARD3D.md`, проверка `cahn-hilliard3d-atlas`).

`Physarum3DAtlasWindow` — атлас чувств, движения, памяти следа и вида с общим снимком следа/агентов и сохранением истории поиска (`PHYSARUM3D.md`, проверка `physarum3d-atlas`).

`Lenia3DAtlasWindow` — атлас μ/σ, радиуса, обоих правил роста, Δt, активных весов оболочек и вида с общим полем и историей поиска (`LENIA3D.md`, проверка `lenia3d-atlas`).

`Kobayashi3DAtlasWindow` — атлас анизотропии, границы, фазовой/тепловой динамики и вида от общего φ/T с точным переносом и возвратом камеры (`KOBAYASHI3D.md`, проверка `kobayashi3d-atlas`).

`Excitable3DAtlasWindow` — атлас активных коэффициентов четырёх возбудимых моделей, диффузии, границ и вида от общего U/V с точным переносом и возвратом (`EXCITABLE3D.md`, проверка `excitable3d-atlas`).

`GinzburgLandau3DAtlasWindow` — атлас c₁/c₃, шагов Δx/Δt, границ и трёх видов от общего Re/Im с проверкой устойчивости и точным возвратом (`GINZBURG_LANDAU3D.md`, проверка `ginzburg-landau3d-atlas`).

`SwiftHohenberg3DAtlasWindow` — атлас r/b/q₀, Δx/Δt и трёх видов от общего проецированного φ с проверкой спектральной полосы и точным возвратом (`SWIFT_HOHENBERG3D.md`, проверка `swift-hohenberg3d-atlas`).

`PhaseFieldCrystal3DAtlasWindow` — атлас ε/q₀/M, Δx/Δt и трёх видов PFC от общего проецированного ψ с сохранением среднего и точным возвратом (`PHASE_FIELD_CRYSTAL3D.md`, проверка `phase-field-crystal3d-atlas`).

`Lbm3DAtlasWindow` — атлас вязкости, скорости потока у препятствий и вида с точным возвратом D3Q19 (`LBM3D.md`, проверка `lbm3d-atlas`).

`BuddhabrotPaletteWindow`, `DomainColoringPaletteWindow`, `DynamicPaletteWindow` (общий для режимов `DynamicSystemWindow` и `TuringWindow`), `Fractal3DPaletteWindow` и `Ifs3DPaletteWindow`, `Ifs3DTransformEditorWindow`, `Flame3DTransformEditorWindow`, `FlameTransformEditorWindow`, `GrayScottPaletteWindow`, `IfsTransformEditorWindow`, `InverseCollatzPaletteWindow`, `JuliaConstantPickerWindow`, `LSystemRandomizerWindow` и `LSystem3DRandomizerWindow`, `LyapunovPaletteWindow`, `MandelbrotPaletteWindow` (также Nova и Коллатц), `NewtonPaletteWindow` (также `BasinExplorerWindow`, `TranscendentalJuliaWindow` и `McMullenWindow`), `NovaParameterSelectorWindow`, `PhoenixParameterExplorerWindow`, `SerpinskyPaletteWindow`.

### Служебные окна

`AboutWindow`, `CloudSaveManagerWindow` и `CloudConflictWindow` (облако FractalCloud, `CLOUD.md`), `CrashDialogWindow`, `ColorPickerWindow`, `ImageExportManagerWindow`, `QuickSwitcherWindow`, `SaveManagerWindow` (по файлу на сохранение, PNG-превью рядом), `ThemeColorPickerWindow`, `ThemeEditorWindow`.

### Общие контролы

`ColorPickerPanel`, `ColorSelectorControl`, `SaveManagerControl`, `FractalControlPanel`, `UniformWrapPanel`, `NumericSpinner`, `NumericInput` (завершение и автокоррекция числового ввода), `DirectionCompass`, `TurtleTurnDial`, `PreparationOverlay`, `RenderProgressOverlay`, `TiledRenderSession` (прогрессивный тайловый предпросмотр двумерных окон), `DeepZoomViewport` (центр, зум, колесо и перетаскивание двумерных окон), `FullscreenToggle` (F11/Esc), `RenderThreadsBox` (выбор числа потоков), `PanelFields` (чтение числовых полей). Панели режимов `Fractal3DWindow`: `Buddhabrot4DEditor`, `LSystem3DEditor`, `LSystemRandomizerPanel`, `HyperbolicHoneycombEditor`, `KleinianEditor`, `AntoineEditor`, `Newton3DEditor` (ввод формул Ньютона 3D), `HopfEditor`, `AbcFlowEditor`, `TuringReactionEditor`, редакторы моделирований `GrayScott3DEditor`, `Turing3DEditor`, `CahnHilliard3DEditor`, `Lenia3DEditor`, `Physarum3DEditor`, `Kobayashi3DEditor`, `Excitable3DEditor`, `GinzburgLandau3DEditor`, `SwiftHohenberg3DEditor`, `PhaseFieldCrystal3DEditor` с общим циклом `Fractal3DLiveSimulation`, стиль подписей `Fractal3DPanelStyles.xaml`.

Менгер, Виксек и пыль Кантора: общий `CubeRuleEditor` — редактор правила 3×3×3 (`CUBE_RULES.md`, проверка `cube-rules`).

Гибрид бульба и бокса: `BulbBoxHybridEditor` — цепочка операций, повороты и сдвиги (`BULBBOX_HYBRID.md`, проверка `bulbbox-hybrid`).

Периодические поверхности: `PeriodicSurfaceEditor` — смешивание семейств, переменная толщина и два лабиринта (`PERIODIC_SURFACES.md`, проверка `periodic-surfaces`).

Многогранники 4D: `Polytope4DEditor` — шесть правильных тел, проекции, сечения и анимация (`POLYTOPES4D.md`, проверка `polytope4d`).
Серпинский 4D: `Fractal3DKind.Sierpinski4D` — рекурсивный симплекс с общей панелью `Polytope4DEditor`, 4D-вращением и окраской по W (`SIERPINSKI4D.md`, проверка `sierpinski4d`).

Додекаэдр Серпинского: `Fractal3DKind.SierpinskiDodecahedron` — 20 копий в вершинах правильного додекаэдра, поколения 0–6 (`SIERPINSKI_DODECAHEDRON.md`, проверка `sierpinski-dodecahedron`).

Спидроны 3D: `Spidron3DEditor` — спидрооктаэдр, стык пары и объёмная мозаика из 35 блоков (`SPIDRONS3D.md`, проверка `spidron-3d`).

Додекаэдр из спидронов: `Fractal3DKind.DodecaSpidron` — замкнутая оболочка из двенадцати спиральных участков (`DODECA_SPIDRON.md`, проверка `dodeca-spidron`).

Квазикристалл 3D: `Quasicrystal3DEditor` — пара золотых ромбоэдров, апериодическая мозаика и подвижный срез (`QUASICRYSTAL3D.md`, проверка `quasicrystal-3d`).

Оригами 3D · Миура: `MiuraEditor` — жёсткое складывание листа из параллелограммов с ползунком и окраской сгибов (`MIURA_ORIGAMI_3D.md`, проверка `miura-origami`).

Спираль Коксетера: `CoxeterSpiralEditor` — цепочка сфер с выбором шара и восьми касающихся соседей (`COXETER_SPIRAL_3D.md`, проверка `coxeter`).

Квантовые орбитали: `QuantumOrbitalEditor` — базисы n/l/m, плотность, фаза и суперпозиции (`QUANTUM_ORBITALS.md`, проверка `quantum-orbitals`).

Суперформула и параметрические поверхности: `ParametricSurfaceEditor` — профили Гилиса, формулы и область u/v, разбиение и сетка (`PARAMETRIC_SURFACES.md`, проверка `parametric-surface`).

Поверхности Римана: `RiemannSurfaceEditor` — корни, логарифм и арксинус, выбор листа и проекции (`RIEMANN_SURFACES.md`, проверка `riemann-surface`).

Объёмные стоячие волны: `StandingWaveEditor` — моды резонатора, биения, узлы и сечения (`STANDING_WAVES.md`, проверка `standing-waves`).

Перколяция и пористые среды 3D: `Percolation3DEditor` — кубическая решётка, кластеры, кратчайший путь и внутренние срезы (`PERCOLATION3D.md`, проверка `percolation3d`).

Ландшафты: `TerrainEditor` — шум, остров/кратер, термическая эрозия и окраска по уклону (`TERRAIN.md`, проверка `terrain`).

## Пользовательские данные, сохранения и миграции

Все данные пользователя лежат в `%LOCALAPPDATA%\Fractal Explorer Studio` (`Infrastructure/AppPaths.cs`), а не рядом с exe. Папку открывает кнопка «Открыть папку с данными» в панели «Настройки» главного окна.

```text
Saves\<режим>\<имя>.json + <имя>.png   # по файлу на сохранение, превью рядом с ним
PointsOfInterest\<режим>\<имя>.png     # превью встроенных точек интереса (кэш)
Palettes\  Themes\  Settings\  Logs\   # палитры, темы, настройки, журнал ошибок
CatalogPreviews\                       # постоянный PNG-кэш всех превью каталога
shadercache\                           # кэш байткода всех GPU-шейдеров Direct3D
Backups\                               # копии файлов, изменённых миграциями
data-version.json                      # достигнутая версия каталога данных
```

Правила:

- Путь к любому пользовательскому файлу — только через `AppPaths` (`GetSavesDirectory`, `GetPaletteFile`, `GetThemeFile`, `GetSettingsFile`, `EnsureDirectoryFor`, `GetShaderCacheFile`). Не писать в `AppContext.BaseDirectory`. «Пересобрать шейдеры» пересоздаёт только `shadercache\`, другие данные не трогает.
- Сохранения режима — наследник `FractalSaveStore<TState>` (`Infrastructure/FractalSaveStore.cs`, классы `*SaveStore.cs`). Категория — имя каталога в `Saves\`; переименовывать её можно только вместе с миграцией.
- **Удаляемые и заменяемые сохранения и превью уходят в Корзину Windows** через `Infrastructure/RecycleBin.cs`; `File.Delete` — только для собственных временных файлов.
- `RecycleBin.ReplaceWith` заменяет файл атомарно через `<имя>.<идентификатор>.bak` и откатывает замену при отказе Корзины; оставшиеся `.bak` (путь — в исключении и журнале) не удалять как мусор.
- Пользовательские палитры всех режимов читаются и пишутся через `Infrastructure/CustomPaletteFile.cs`: файл, который не прочитался, — запись в журнал и блокировка записи до перезапуска (окно палитр показывает `LoadWarning`), запись — через временный файл с атомарной заменой. Не снимать блокировку сохранением неполного списка поверх повреждённого файла; новое хранилище палитр — тоже через `CustomPaletteFile`. Избранное и недавние после неудачного чтения тоже не перезаписываются.
- Изменение формата сохранения (переименование или перенос свойства, смена единиц) — `SaveFormatUpgrade` в конец списка в `Infrastructure/Migrations/SaveFormat.cs`; файл несёт `SaveFormatVersion`, апгрейды применяются при чтении. Выпущенные апгрейды не править и не удалять.
- Изменение раскладки данных, палитр или настроек — новый `IUserDataMigration` (версия +1) в конец списка `Infrastructure/Migrations/UserDataMigrator.cs`. Шаг повторяем после сбоя; файлы менять через `context.RewriteFile` или после `context.BackUp`. Миграции идут в `App.xaml.cs` до тем и окон; сбой не блокирует запуск. Шаг 1 переносит старую папку `Saves` рядом с exe (только чтение), шаг 2 создаёт кэш превью каталога.
- Проверки и инструменты не трогают настоящие данные: `AppPaths.OverrideDataRoot` перенаправляет каталог (Verification — в `bin/.../VerificationData`, ScreenshotGen — в `bin/.../ScreenshotData`), `RecycleBin.SendOverrideForTests` подменяет Корзину.

Статусы замечаний аудита от 5 октября 2026 — в `FractalExplorerWPF/AUDIT_STATUS.md`. Оба замечания галереи Жюлиа не актуальны после удаления `JuliaGalleryWindow` (`fe82c37`); не переносить их автоматически на карту выбора C.

## Скриншоты окон для документации

`FractalExplorerWPF/ScreenshotGen/` снимает каждое окно (пункты каталога, их редакторы, служебные окна) в PNG с рамкой Windows. Запускай, только когда пользователь просит (пере)сделать скриншоты для документации.

```powershell
dotnet build .\FractalExplorerWPF\ScreenshotGen\ScreenshotGen.csproj
dotnet run --project .\FractalExplorerWPF\ScreenshotGen\ScreenshotGen.csproj -- .\Pictures\WPF
```

Полный набор занимает несколько минут; аргумент `smoke` в конце делает 4 быстрых скриншота, `--only=<LaunchKey>` (например, `--only=Ikeda`) — один пункт с редакторами (со `smoke` не совмещается). Устройство инструмента и порядок поддержки — в `FractalExplorerWPF/ScreenshotGen/README.md`. При добавлении, удалении или переименовании окна обновляй и список внутри инструмента.

## Сборка и проверка

Команды запускай из корня репозитория:

```powershell
dotnet build .\FractalExplorerWPF\FractalExplorerWPF\FractalExplorerWPF.slnx
dotnet run --project .\FractalExplorerWPF\FractalExplorerWPF\FractalExplorerWPF\FractalExplorerWPF.csproj
```

Минимальная обязательная проверка изменений — успешная сборка WPF-решения. Автоматические проверки без показа окон и захвата экрана — отдельный проект:

```powershell
dotnet run --project .\FractalExplorerWPF\Verification\SavePreviewVerification.csproj -- <группа>
```

Без аргумента (или `all`) идёт полный набор — больше десяти минут. Первым аргументом выбирается группа; для многих после неё можно указать папку для PNG-снимков. **Что проверяет каждая группа — в [FractalExplorerWPF/Verification/README.md](FractalExplorerWPF/Verification/README.md)**; там же устройство проекта проверок (`Program.cs` — точка входа, группы — в отдельных `*Verification.cs`). Изменяя режим, прогоняй его группу. **Для изменений только ввода достаточно сборки, `numeric-input` и адресных проверок чтения/сохранения параметров. Не запускай полный рендер и длительные CPU/GPU-симуляции по всем затронутым окнам: компьютер пользователя не выдерживает такую нагрузку. Тяжёлые группы — только при изменении вычислительного алгоритма или по явной просьбе пользователя.**

- Сохранения, данные, облако, каталог: `manager`, `cloud`, `cloud-live` (только анонимные GET к настоящему серверу), `catalog [--out папка]`, `catalog-cache`, `numeric`, `numeric-input`, `ui-computation` (отзывчивость UI, отмена и актуальность CPU-поисков), `shadercache`.
- Двумерные режимы и глубокий зум: `deep`, `extreme`, `phoenix`, `newton`, `mandelbrot-saves`, `julia-saves`, `julia-family`, `julia-gpu`, `perpendicular-family`, `folded-cubic`, `folded-polynomials`, `basins`, `transcendental-julia`, `transcendental-rays`, `planar`, `sprott`, `symmetric-icons`, `popcorn`, `hopalong`, `snow-crystal`, `sandpile`, `lsystemrandom`, `tiled-preview [--record|--compare файл]` (попиксельная сверка тайлового предпросмотра до и после правки), `deep-viewport [--record|--compare файл]` (центр и зум окон с глубоким зумом), `deep-frames [--record|--compare файл] [--time]` (хеши кадров всех пертурбационных ядер, полминуты), `rauzy [--out папка]`, `laboratory [--record|--compare файл]` (хеши кадров всех лабораторий во всех режимах, меньше минуты), `shader-sources [--record|--compare файл] [--compile префикс]` (хеши исходников всех GPU-шейдеров без ГП, секунды; `--compile ""` — и байткода, около трёх минут), `poi [фильтр] [--out папка]` (при добавлении или правке точки интереса прогоняй её группу и смотри PNG), `poi-probe`.
- Gray–Scott и Тьюринг: `gray-scott`, `gray-scott-gpu`, `gray-scott-random`, `turing`, `turing-gpu`, `turing-reactions`.
- Трёхмерные режимы: `fractal3d`, `cube-rules [--out папка]`, `quaternion-julia [--out папка]`, `phoenix3d [--out папка]`, `fractal3d-modes [--record|--compare файл]` (всё, что зависит от режима, без ГП), `preparation3d`, `picker-marker`, `terrain`, `kifs`, `kleinian`, `antoine`, `flame3d`, `attractors`, `buddhabrot4d`, `lsystem3d`, `dla3d`, `lichtenberg3d`, `hopf`, `abc-flow`, `hyperbolic-honeycomb`, `implicit-surface`, `periodic-surfaces`, `lyapunov3d`, `newton3d`, `gray-scott3d`, `turing3d`, `cahn-hilliard3d`, `lenia3d`, `physarum3d`, `physarum-random`, `kobayashi3d`, `kobayashi-random`, `excitable3d`, `ginzburg-landau3d`, `swift-hohenberg3d`, `phase-field-crystal3d` (нужен Direct3D 11).
- Замеры в Release (`dotnet run -c Release …`): `gray-scott-perf`, `turing-perf`, `cahn-hilliard-perf`, `catalog-perf [папка отчёта]`, `force-graph-perf [--out папка]` (не входят в `all` и не меняют настоящие данные).

Сценарии ручной проверки — в `FractalExplorerWPF/Verification/README.md`. Не редактируй `bin/` и `obj/` и не добавляй их содержимое в репозиторий.
