# Атласы трёхмерных режимов WPF

Ниже перечислены режимы `Fractal3DKind` с параметрическими атласами.
Лаборатория многогранников 4D использует собственную панель с анимацией сечений
и вращений; отдельного атласа у неё нет (`POLYTOPES4D.md`).
Пресеты и внутренние семейства одного режима считаются вместе.
Атласы дополняют редакторы правил, рандомайзеры и поиск форм.
Для живых симуляций используются отдельные пробные запуски с одинаковыми
начальными условиями и числом шагов; при изменении шага времени длительность
наблюдения меняется. Общий механизм внедрён в Gray–Scott.

## Реализованные атласы

| Режим | Атлас |
|---|---|
| Мандельбульб | `MandelbulbAtlasWindow` |
| Жюлиабульб | `JuliabulbAtlasWindow` |
| Мандельбокс | `MandelboxAtlasWindow` |
| Гибрид бульба и бокса | `BulbBoxHybridAtlasWindow` |
| KIFS | `KifsAtlasWindow` |
| Тетраэдр Серпинского | `SierpinskiAtlasWindow` |
| Периодические поверхности | `PeriodicSurfaceAtlasWindow` |
| Неявные поверхности | `ImplicitSurfaceAtlasWindow` |
| Кватернионное Жюлиа | `QuaternionJuliaAtlasWindow` |
| Phoenix 3D | `Phoenix3DAtlasWindow` |
| Ньютон 3D | `Newton3DAtlasWindow` |
| Ляпунов 3D | `Lyapunov3DAtlasWindow` |
| Tricomplex Mandelbrot | `TricomplexAtlasWindow` |
| Группы Клейна | `KleinianAtlasWindow` |
| Ожерелье Антуана | `AntoineAtlasWindow` |
| Ландшафты | `TerrainAtlasWindow` |
| Горящий корабль 3D | `BurningShipAtlasWindow` |
| Горящий корабль 3D — Жюлиа | `BurningShipJuliaAtlasWindow` |
| Расслоение Хопфа | `HopfAtlasWindow` |
| Гиперболические соты | `HyperbolicHoneycombAtlasWindow` |
| ABC-поток | `AbcFlowAtlasWindow` |
| Губка Менгера | `CubeRuleAtlasWindow` |
| Виксек | `CubeRuleAtlasWindow` |
| Пыль Кантора | `CubeRuleAtlasWindow` |
| Аполлонова упаковка сфер | `ApollonianPackingAtlasWindow` — поколения и окраска |
| IFS 3D | `Ifs3DAtlasWindow` — выбранное преобразование |
| Fractal Flame 3D | `Flame3DAtlasWindow` — выбранный слой |
| Странные аттракторы | `Attractor3DAtlasWindow` — коэффициенты, шаг и начальная точка |
| DLA 3D | `Dla3DAtlasWindow` — затравка и параметры роста |
| L-системы 3D | `LSystem3DAtlasWindow` — параметры применённой грамматики |
| Буддаброт 4D | `Buddhabrot4DAtlasWindow` — проекции, повороты, орбиты и RGB |
| Фигуры Лихтенберга 3D | `Lichtenberg3DAtlasWindow` — ветвление, электроды, сетка и seed |
| Gray–Scott 3D | `GrayScott3DAtlasWindow` — независимые прогоны от общего поля |
| Тьюринг 3D | `Turing3DAtlasWindow` — активные параметры четырёх реакций и масштабов |
| Кан–Хиллиард 3D | `CahnHilliard3DAtlasWindow` — динамика, уровень и фаза от общего поля |
| Physarum 3D | `Physarum3DAtlasWindow` — параметры агентов и следа от общего снимка |
| Lenia 3D | `Lenia3DAtlasWindow` — ядро и оба правила роста от общего поля |
| Кобаяси 3D | `Kobayashi3DAtlasWindow` — фазовая/тепловая динамика от общих φ/T |
| Возбудимая среда 3D | `Excitable3DAtlasWindow` — четыре модели, диффузия, границы и вид от общего U/V |
| Гинзбург–Ландау 3D | `GinzburgLandau3DAtlasWindow` — c₁/c₃, шаги, границы и вид от общих Re/Im |
| Свифт–Хоэнберг 3D | `SwiftHohenberg3DAtlasWindow` — r/b/q₀, шаги и вид от общего проецированного φ |
| Фазовое поле кристалла 3D | `PhaseFieldCrystal3DAtlasWindow` — ε/q₀/M, шаги и вид от общего ψ с сохранением среднего |
| Гидродинамика LBM 3D | `Lbm3DAtlasWindow` — вязкость, скорость у препятствий, поле, порог и срез от общего снимка D3Q19 |

Основные источники для сверки: `Models/Fractal3DKind.cs`, реестр
`Models/Fractal3DCatalog.cs`, адаптеры `Views/*AtlasWindow.cs` и
группы проверок в [Verification/README.md](Verification/README.md).
