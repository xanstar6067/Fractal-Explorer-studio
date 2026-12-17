struct PSInput
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
};

cbuffer FrameConstants : register(b0)
{
    float4 Resolution;        // xy — размер полного кадра, zw — смещение текущей полосы
    float4 CameraPosition;    // xyz — положение камеры, w — масштаб поля зрения
    float4 CameraRight;
    float4 CameraUp;
    float4 CameraForward;
    float4 March;             // x — шаги, y — детализация, z — дальность, w — итерации
    float4 ShapeA;            // x — степень/масштаб, y — мин. радиус², z — предел свёртки, w — радиус вылета
    float4 ShapeB;            // константа C
    float4 ShapeC;            // x — срез w, y — масштаб окраски, z — сдвиг окраски
    float4 Light;             // xyz — направление на источник, w — сила бликов
    float4 Surface;           // rgb — цвет материала, a — сила затенения
    float4 BackgroundTop;
    float4 BackgroundBottom;
    float4 Flags;             // x — режим окраски, y — жёсткость теней (0 — выкл), z — затенение, w — фоновый свет
    float4 Probe;             // x — 0: обычный кадр, 1: расстояние до поверхности вдоль луча
    float4 PickerMarker;      // xyz — C, w — радиус зелёной минисферы редактора
    float4 Style;             // x — шейдер освещения, y — сила эффекта, z — влияние неба
    float4 LightColor;        // rgb — цвет источника света
    float4 PaletteInfo;       // x — число цветов, y — повтор, z — полосы, w — гамма
    float4 HomeCamera;        // xyz — положение камеры в стартовом виде
    float4 BoxInversion;      // x — форма, y — вытяжение Z, z — показатель скругления
    float4 Palette[16];       // rgb — опорные цвета градиента
};

#if FRACTAL_KIND == KIND_ApollonianPacking
cbuffer ApollonianTree : register(b1)
{
    float4 SphereTree[4095]; // xyz — центр, w — радиус; листья начинаются с 2047
};
#endif

PSInput VSMain(uint id : SV_VertexID)
{
    float2 uv = float2((id << 1) & 2, id & 2);
    PSInput output;
    output.position = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    output.uv = uv;
    return output;
}

// Геометрия режима со своей картой расстояния (Fractal3DShader.Build): ландшафт, Хопф,
// L-система и ABC-поток, гиперболические соты, неявные и периодические поверхности.
#include "@ModeGeometry"
float BoxDistance(float3 p, float3 b)
{
    float3 q = abs(p) - b;
    return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
}

float3 RepeatSpace(float3 v, float period)
{
    return v - period * floor(v / period);
}

#if FRACTAL_KIND == KIND_Mandelbox || FRACTAL_KIND == KIND_BulbBoxHybrid
// Граница звездообразной формы задаётся однородной нормой q(z)=1.
// Инверсия z/q(z)^2 совпадает с формулой I^2*z/|z|^2 из статьи,
// где I — пересечение луча через z с выбранной границей.
float ShapeInversionFactorFor(float3 z, float minRadius2, float4 inversion, out float derivativeGain)
{
    int shape = (int)inversion.x;
    float r2 = dot(z, z);
    if (shape == 0)
    {
        float factor = r2 < minRadius2 ? 1.0 / max(minRadius2, 1e-6)
            : r2 < 1.0 ? 1.0 / max(r2, 1e-6) : 1.0;
        derivativeGain = factor;
        return factor;
    }

    float stretch = shape == 1 ? 1.0 : max(inversion.y, 0.5);
    float3 axes = float3(1.0, 1.0, stretch);
    float3 a = z / axes;
    float3 aa = abs(a);
    float q;
    float3 gradient;
    if (shape == 1)
    {
        q = max(aa.x, max(aa.y, aa.z));
        gradient = aa.x >= aa.y && aa.x >= aa.z ? float3(sign(a.x), 0, 0)
            : aa.y >= aa.z ? float3(0, sign(a.y), 0) : float3(0, 0, sign(a.z));
    }
    else
    {
        float power = shape == 2 ? 2.0 : clamp(inversion.z, 2.0, 16.0);
        float3 terms = pow(aa, power);
        float sum = max(terms.x + terms.y + terms.z, 1e-12);
        q = pow(sum, 1.0 / power);
        gradient = sign(a) * pow(aa, power - 1.0) / (pow(q, power - 1.0) * axes);
    }

    float q2 = q * q;
    float factor = q2 < minRadius2 ? 1.0 / max(minRadius2, 1e-6)
        : q2 < 1.0 ? 1.0 / max(q2, 1e-6) : 1.0;
    derivativeGain = factor;
    if (q2 >= minRadius2 && q2 < 1.0)
    {
        // Максимальное сингулярное число якобиана инверсии.
        // При сферической норме равно factor; у рёбер куба даёт запас для DE.
        float tangent = sqrt(max(r2 * dot(gradient, gradient) / max(q2, 1e-12) - 1.0, 0.0));
        derivativeGain *= sqrt(1.0 + tangent * tangent) + tangent;
    }
    return factor;
}

float ShapeInversionFactor(float3 z, float minRadius2, out float derivativeGain)
{
    return ShapeInversionFactorFor(z, minRadius2, BoxInversion, derivativeGain);
}
#endif

float4 QuaternionSquare(float4 a)
{
    return float4(a.x * a.x - dot(a.yzw, a.yzw), 2.0 * a.x * a.yzw);
}

float4 QuaternionMultiply(float4 a, float4 b)
{
    return float4(a.x * b.x - dot(a.yzw, b.yzw),
        a.x * b.yzw + b.x * a.yzw + cross(a.yzw, b.yzw));
}

// Расстояние орбиты до ближайшей координатной плоскости: вторая ловушка, дающая рисунок
// вдоль осей там, где сферическая ловушка даёт кольца.
float MinAxis(float3 v)
{
    float3 a = abs(v);
    return min(a.x, min(a.y, a.z));
}

// Во сколько раз шаг луча должен быть короче оценки расстояния из последнего вызова Map.
// Сама поверхность (где оценка меньше порога) от этого не меняется — только длина шага,
// чтобы луч не перескакивал тонкие слои там, где оценка завышена.
static float StepScale = 1.0;
// Оценка Мандельбокса местами завышена: луч с полным шагом проскакивал поверхностный
// слой и выедал в стенах тёмные полости. При 0.6 под острым углом ещё пропадали выступы
// на рёбрах; с 0.35 кадр совпадает с трассировкой шагом 0.1 до шума субпиксельных деталей.
#define BOX_STEP 0.35
// Нижняя граница запаса у полюсов бульбов. Произведение множителей по всем итерациям
// быстро становится крошечным, и тогда луч тратит все шаги, не дойдя до поверхности.
#define BULB_STEP_FLOOR 0.125
// Шаг гибрида. Произведение поправок бульба по итерациям у него почти всегда упиралось
// в нижнюю границу 0.15, и внутри фигуры лучи тратили весь лимит, не дойдя до стенок:
// вместо них в кадре мигали дыры. Сверка с трассировкой шагом 0.05 без лимита шагов
// (изнутри, снаружи и у полюса) показала, что 0.5 уже сходится до шума субпиксельных
// деталей, а полный шаг начинает проскакивать поверхность — 0.5 оставляет двойной запас.
#define HYBRID_STEP 0.5

#include "@HybridProgram"

#if FRACTAL_KIND == KIND_MengerSponge || FRACTAL_KIND == KIND_Vicsek || FRACTAL_KIND == KIND_CantorDust || FRACTAL_KIND == KIND_JerusalemCube
#define HAS_CUBE_CELL_TRACE
static float3 CubeNormal = float3(0, 0, 1);

#if FRACTAL_KIND == KIND_JerusalemCube
bool UsesCubeCellTrace() { return true; }

// Доли ребра родительского куба. Между углами остаётся ровно одна малая копия.
static const float JerusalemCorner = 0.414213562373095;
static const float JerusalemEdge = 1.0 - 2.0 * JerusalemCorner;

bool CubeCell(float3 p, out float3 lower, out float3 size, out float4 trap)
{
    lower = -1;
    size = 2;
    trap = float4(length(p), MinAxis(p), 0, length(p));
    [loop] for (int depth = 0; depth < (int)ShapeA.x; depth++)
    {
        float3 local = (p - lower) / size;
        float3 side = step(0.5, local);
        float3 inward = min(local, 1.0 - local);
        float3 center = step(JerusalemCorner, inward);
        float3 edge = 1.0 - step(JerusalemEdge, inward);
        float centerCount = center.x + center.y + center.z;
        if (centerCount == 0)
        {
            lower += side * (1.0 - JerusalemCorner) * size;
            size *= JerusalemCorner;
        }
        else if (centerCount == 1 && edge.x + edge.y + edge.z == 2)
        {
            lower += lerp(side * (1.0 - JerusalemEdge), JerusalemCorner, center) * size;
            size *= JerusalemEdge;
        }
        else
        {
            // Границы пустого прямоугольного блока в неравномерной сетке.
            float3 lo = lerp(lerp(JerusalemEdge, 0.0, edge), JerusalemCorner, center);
            float3 hi = lerp(lerp(JerusalemCorner, JerusalemEdge, edge), 1.0 - JerusalemCorner, center);
            lower += lerp(lo, 1.0 - hi, side) * size;
            size *= hi - lo;
            return false;
        }
    }
    return true;
}
#else
bool UsesCubeCellTrace() { return BoxInversion.w > .5; }

uint CubeMask() { return (uint)ShapeB.x | ((uint)ShapeB.y << 14); }

// Находит самый крупный пустой кубик либо заполненный кубик конечного поколения.
bool CubeCell(float3 p, out float3 lower, out float3 size, out float4 trap)
{
    lower = float3(-1, -1, -1);
    float width = 2;
    size = width;
    trap = float4(length(p), MinAxis(p), 0, length(p));
    uint mask = CubeMask();
    [loop] for (int depth = 0; depth < min((int)March.w, 12); depth++)
    {
        width /= 3;
        size = width;
        int3 digit = clamp((int3)floor((p - lower) / width), 0, 2);
        lower += (float3)digit * width;
        float3 local = (p - lower) / width * 2 - 1;
        trap = float4(min(trap.x, length(local)), min(trap.y, MinAxis(local)), depth, length(local));
        if ((mask & (1u << (digit.x + 3 * digit.y + 9 * digit.z))) == 0u) return false;
    }
    return true;
}
#endif

// Только локальная оценка для затенения и масштаба. Пересечения считаются точным
// проходом по иерархии, поскольку периодический DE даёт ложные крышки у асимметричных правил.
float CubeMap(float3 p, out float4 trap)
{
    trap = float4(length(p), MinAxis(p), 0, length(p));
    float outer = BoxDistance(p, float3(1, 1, 1));
    if (outer > 0) return outer;
    float3 lower, size;
    bool filled = CubeCell(p, lower, size, trap);
    float distance = max(-BoxDistance(p - lower - size * .5, size * .5), 0);
    return filled ? -distance : distance;
}

bool TraceCubeCells(float3 origin, float3 direction, float maxDistance,
                    out float travelled, out int usedSteps, out float4 trap)
{
    travelled = 0; usedSteps = 0; trap = 0;
#if FRACTAL_KIND != KIND_JerusalemCube
    if (CubeMask() == 0u) return false;
#endif
    float3 safe = float3(abs(direction.x) > 1e-12 ? direction.x : 1e-12,
        abs(direction.y) > 1e-12 ? direction.y : 1e-12, abs(direction.z) > 1e-12 ? direction.z : 1e-12);
    float3 inverse = 1 / safe;
    float3 t0 = (-1 - origin) * inverse;
    float3 t1 = (1 - origin) * inverse;
    float3 near = min(t0, t1), far = max(t0, t1);
    float entry = max(near.x, max(near.y, near.z));
    float exit = min(far.x, min(far.y, far.z));
    if (exit <= max(entry, 0) || entry > maxDistance) return false;
#if FRACTAL_KIND == KIND_JerusalemCube
    if (ShapeA.x == 0)
#else
    if (CubeMask() == 134217727u)
#endif
    {
        bool inside = all(abs(origin) < 1);
        travelled = inside ? exit : max(entry, 0);
        int face = inside ? (far.x <= far.y && far.x <= far.z ? 0 : far.y <= far.z ? 1 : 2)
            : (near.x >= near.y && near.x >= near.z ? 0 : near.y >= near.z ? 1 : 2);
        CubeNormal = (inside ? 1 : -1) * sign(safe) * float3(face == 0, face == 1, face == 2);
        trap = float4(length(origin + direction * travelled), 0, 0, 1);
        usedSteps = 1;
        return travelled <= maxDistance;
    }
    float3 lower, size; float4 unused;
    bool leaving = all(abs(origin) < 1) && CubeCell(origin, lower, size, unused);
    travelled = max(entry, 0);
    int axis = near.x >= near.y && near.x >= near.z ? 0 : near.y >= near.z ? 1 : 2;
    CubeNormal = -sign(safe) * float3(axis == 0, axis == 1, axis == 2);
    [loop] for (int step = 0; step < (int)March.x; step++)
    {
        usedSteps = step + 1;
        float nudge = max(2e-7, abs(travelled) * 2e-7);
        float3 p = origin + direction * (travelled + nudge);
        bool inRoot = all(abs(p) < 1);
        bool filled = inRoot && CubeCell(p, lower, size, trap);
        if (filled != leaving)
        {
            CubeNormal = (leaving ? 1 : -1) * sign(safe) * float3(axis == 0, axis == 1, axis == 2);
            return travelled <= maxDistance;
        }
        if (!inRoot) return false;
        // Перескакиваем только заведомо пустой узел либо заполненный лист.
        // Общие грани оставленных соседей не завершают луч изнутри.
        float3 boundary = float3(direction.x >= 0 ? lower.x + size.x : lower.x,
            direction.y >= 0 ? lower.y + size.y : lower.y, direction.z >= 0 ? lower.z + size.z : lower.z);
        float3 next = (boundary - origin) * inverse;
        next = float3(abs(direction.x) < 1e-12 ? 1e20 : next.x,
            abs(direction.y) < 1e-12 ? 1e20 : next.y, abs(direction.z) < 1e-12 ? 1e20 : next.z);
        axis = next.x <= next.y && next.x <= next.z ? 0 : next.y <= next.z ? 1 : 2;
        travelled = max(next[axis], travelled + nudge);
        if (travelled > maxDistance || travelled > exit + nudge) return false;
    }
    return false;
}
#endif

// Дистанционная оценка до поверхности фрактала. trap — данные орбиты, из которых берётся
// цвет: x — минимальный радиус, y — минимум по осям, z — номер последней итерации
// (у вылетающих орбит это итерация вылета, у остальных — итерация минимума),
// w — радиус на выходе. В тенях и нормалях эти величины не читаются, и компилятор
// выбрасывает их расчёт вместе с мёртвым кодом.
#if FRACTAL_KIND == KIND_Tricomplex
void AddAxis(int axis, float v, inout float4 re, inout float4 im)
{
    float4 b = float4(v,-v,v,-v), c = float4(v,v,-v,-v), d = float4(v,-v,-v,v);
    if (axis == 0) re += v;
    if (axis == 1) im += v;
    if (axis == 2) im += b;
    if (axis == 3) re -= b;
    if (axis == 4) im += c;
    if (axis == 5) re -= c;
    if (axis == 6) re -= d;
    if (axis == 7) im -= d;
}
#endif

float Map(float3 p, out float4 trap)
{
    int iterations = (int)March.w;
    StepScale = 1.0;
    float trapRadius2 = 1e20;
    float trapAxis = 1e20;
    float trapIndex = 0.0;

#if defined(HAS_CUBE_CELL_TRACE) && FRACTAL_KIND != KIND_JerusalemCube
    if (UsesCubeCellTrace()) return CubeMap(p, trap);
#endif

#if FRACTAL_KIND == KIND_JerusalemCube
    return CubeMap(p, trap);
#elif (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    return LMap(p, trap);
#elif FRACTAL_KIND == KIND_Polytope4D
    return PolytopeMap(p, trap);
#elif FRACTAL_KIND == KIND_Hopf
    return HopfMap(p, trap);
#elif FRACTAL_KIND == KIND_Kleinian
    return KleinianMap(p, trap);
#elif FRACTAL_KIND == KIND_AntoineNecklace
    return AntoineMap(p, trap);
#elif FRACTAL_KIND == KIND_SierpinskiDodecahedron
    trap = 0;
    return SierpinskiDodecahedronMap(p, (int)ShapeA.y);
#elif FRACTAL_KIND == KIND_HyperbolicHoneycomb
    return HyperbolicMap(p, trap);
#elif FRACTAL_KIND == KIND_PeriodicSurfaces
    return PeriodicMap(p, trap);
#elif FRACTAL_KIND == KIND_ImplicitSurface
    return ImplicitMap(p, trap);
#elif FRACTAL_KIND == KIND_Terrain
    float2 slope;
    float height = TerrainHeight(p.xz, slope);
    trap = 0;
    float edge = max(abs(p.x), abs(p.z)) - ShapeA.x * 0.5;
    return max(edge, (p.y - height) / sqrt(1.0 + dot(slope, slope)));
#elif FRACTAL_KIND == KIND_Mandelbox

    float scale = ShapeA.x;
    float minRadius2 = ShapeA.y;
    float foldingLimit = ShapeA.z;
    float bailout = ShapeA.w;

    float3 z = p;
    float dr = 1.0;
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        trapIndex = (float)i;
        z = clamp(z, -foldingLimit, foldingLimit) * 2.0 - z;
        float r2 = dot(z, z);
        trapRadius2 = min(trapRadius2, r2);
        trapAxis = min(trapAxis, MinAxis(z));
        float foldGain;
        float foldFactor = ShapeInversionFactor(z, minRadius2, foldGain);
        z *= foldFactor;
        dr *= foldGain;
        z = scale * z + p;
        dr = dr * abs(scale) + 1.0;
        if (dot(z, z) > bailout) break;
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(z));
    StepScale = BOX_STEP;
    return length(z) / max(abs(dr), 1e-9);

#elif FRACTAL_KIND == KIND_BulbBoxHybrid

    if (HybridInfo.x > 0) return HybridMap(p, trap);

    float power = ShapeA.x;
    float minRadius2 = ShapeA.y;
    float foldLimit = ShapeA.z;
    float bailout = ShapeA.w;
    float boxScale = ShapeB.x;
    float mixAmount = saturate(ShapeB.y);
    int bulbSteps = max(1, (int)ShapeB.z);
    int boxSteps = max(1, (int)ShapeB.w);
    bool bulbFirst = ShapeC.w < 0.5;
    float3 z = p;
    float dr = 1.0;
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        float r = length(z);
        trapIndex = (float)i;
        trapRadius2 = min(trapRadius2, r * r);
        trapAxis = min(trapAxis, MinAxis(z));
        if (r > bailout) break;

        // Две кандидатные операции получают одну точку. Доля 0 даёт строгое
        // чередование, 0.5 — равную смесь, 1 меняет операции местами.
        int phase = i % (bulbSteps + boxSteps);
        bool bulbActive = bulbFirst ? phase < bulbSteps : phase >= boxSteps;
        float bulbWeight = bulbActive ? 1.0 - mixAmount : mixAmount;

        float invR = 1.0 / max(r, 1e-12);
        float theta = acos(clamp(z.z * invR, -1.0, 1.0));
        float phi = atan2(z.y, z.x);
        float bulbGain = power * pow(max(r, 1e-12), power - 1.0);
        float zr = pow(r, power);
        theta *= power;
        phi *= power;
        float3 bulb = zr * float3(sin(theta) * cos(phi), sin(theta) * sin(phi), cos(theta));

        float3 box = clamp(z, -foldLimit, foldLimit) * 2.0 - z;
        float foldGain;
        float foldFactor = ShapeInversionFactor(box, minRadius2, foldGain);
        box *= boxScale * foldFactor;
        float boxGain = abs(boxScale) * foldGain;

        z = lerp(box, bulb, bulbWeight) + p;
        dr = dr * lerp(boxGain, bulbGain, bulbWeight) + 1.0;
    }
    float finalRadius = length(z);
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, finalRadius);
    StepScale = HYBRID_STEP;
    return min(0.5 * log(max(finalRadius, 1.000001)), 1.0) *
        finalRadius / max(dr, 1e-9);

#elif FRACTAL_KIND == KIND_MengerSponge

    float d = BoxDistance(p, float3(1.0, 1.0, 1.0));
    float s = 1.0;
    float3 last = p;
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        float3 a = RepeatSpace(p * s, 2.0) - 1.0;
        s *= 3.0;
        float3 r = abs(1.0 - 3.0 * abs(a));
        float da = max(r.x, r.y);
        float db = max(r.y, r.z);
        float dc = max(r.z, r.x);
        float c = (min(da, min(db, dc)) - 1.0) / s;
        float r2 = dot(a, a);
        if (r2 < trapRadius2) { trapRadius2 = r2; trapIndex = (float)i; }
        trapAxis = min(trapAxis, MinAxis(a));
        last = a;
        d = max(d, c);
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(last));
    return d;

#elif FRACTAL_KIND == KIND_Vicsek || FRACTAL_KIND == KIND_CantorDust

    // Каждая итерация проверяет один разряд трёхмерной сетки 3×3×3.
    // Для Вицека остаются три пересекающихся осевых бруска (7 кубиков),
    // для пыли Кантора — восемь угловых кубиков. Расстояние до каждого
    // уровня даёт консервативную оценку расстояния до их пересечения.
    float outer = BoxDistance(p, float3(1.0, 1.0, 1.0));
    float detail = -1e20;
    float scale = 1.0;
    float3 last = p;
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        float3 a = RepeatSpace(p * scale + 1.0, 2.0) - 1.0;
#if FRACTAL_KIND == KIND_Vicsek
        float level = min(
            BoxDistance(a, float3(1.0, 1.0 / 3.0, 1.0 / 3.0)),
            min(BoxDistance(a, float3(1.0 / 3.0, 1.0, 1.0 / 3.0)),
                BoxDistance(a, float3(1.0 / 3.0, 1.0 / 3.0, 1.0))));
#else
        float3 corner = abs(a) - float3(2.0 / 3.0, 2.0 / 3.0, 2.0 / 3.0);
        float level = BoxDistance(corner, float3(1.0 / 3.0, 1.0 / 3.0, 1.0 / 3.0));
#endif
        detail = max(detail, level / scale);
        float r2 = dot(a, a);
        if (r2 < trapRadius2) { trapRadius2 = r2; trapIndex = (float)i; }
        trapAxis = min(trapAxis, MinAxis(a));
        last = a;
        scale *= 3.0;
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(last));
    // Смещение измеряется в единицах самого мелкого кубика; 1 — классика.
    return max(outer, detail - (ShapeA.x - 1.0) / scale);

#elif FRACTAL_KIND == KIND_SierpinskiTetrahedron

    float scale = ShapeA.x;
    const float3 a1 = float3(1.0, 1.0, 1.0);
    const float3 a2 = float3(-1.0, -1.0, 1.0);
    const float3 a3 = float3(1.0, -1.0, -1.0);
    const float3 a4 = float3(-1.0, 1.0, -1.0);

    float3 z = p;
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        float3 c = a1;
        float nearest = length(z - a1);
        float d = length(z - a2);
        if (d < nearest) { c = a2; nearest = d; }
        d = length(z - a3);
        if (d < nearest) { c = a3; nearest = d; }
        d = length(z - a4);
        if (d < nearest) { c = a4; nearest = d; }
        z = scale * z - c * (scale - 1.0);
        float r2 = dot(z, z);
        if (r2 < trapRadius2) { trapRadius2 = r2; trapIndex = (float)i; }
        trapAxis = min(trapAxis, MinAxis(z));
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(z));
    return length(z) * pow(max(abs(scale), 1.0001), -float(iterations));

#elif FRACTAL_KIND == KIND_Kifs

    // Piecewise isometries (plane reflections and rotations) followed by uniform
    // scaling: the Lipschitz factor is exactly scale^n. The terminal primitive
    // gives a finite-depth KIFS solid; subtracting its radius retains interiors.
    float3 z = p;
    float scale = ShapeA.x;
    float inverseScale = 1.0;
    float bound = max(length(ShapeB.xyz), ShapeB.w * 1.732051);
    float3 sn = sin(BoxInversion.xyz), cs = cos(BoxInversion.xyz);
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        int symmetry = (int)ShapeA.y;
        if (symmetry == 0)
        {
            if (z.x + z.y < 0) z.xy = -z.yx;
            if (z.x + z.z < 0) z.xz = -z.zx;
            if (z.y + z.z < 0) z.yz = -z.zy;
        }
        else if (symmetry == 1)
        {
            z = abs(z);
            if (z.x < z.y) z.xy = z.yx;
            if (z.x < z.z) z.xz = z.zx;
            if (z.y < z.z) z.yz = z.zy;
        }
        else if (symmetry == 2) z = abs(z);
        else
        {
            float angle = 3.14159265359 / ShapeA.z;
            float phi = atan2(z.y, z.x);
            phi = abs(phi - 2 * angle * floor((phi + angle) / (2 * angle)));
            z.xy = length(z.xy) * float2(cos(phi), sin(phi));
            z.z = abs(z.z);
        }
        z.yz = float2(cs.x*z.y - sn.x*z.z, sn.x*z.y + cs.x*z.z);
        z.xz = float2(cs.y*z.x + sn.y*z.z, -sn.y*z.x + cs.y*z.z);
        z.xy = float2(cs.z*z.x - sn.z*z.y, sn.z*z.x + cs.z*z.y);
        z = scale * z - (scale - 1) * ShapeB.xyz;
        inverseScale /= scale;
        float r2 = dot(z, z);
        if (r2 < trapRadius2) { trapRadius2 = r2; trapIndex = (float)i; }
        trapAxis = min(trapAxis, MinAxis(z));
        // Outside the invariant bounding sphere the orbit cannot return. A lower
        // bound prevents overflow at high depth without stepping through detail.
        if (r2 > 256 * bound * bound)
        {
            trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(z));
            return (length(z) - bound) * inverseScale;
        }
    }
    float d = length(z) - ShapeB.w;
    if (BoxInversion.w == 1) d = BoxDistance(z, ShapeB.www);
    if (BoxInversion.w == 2) d = (dot(abs(z), float3(1,1,1)) - ShapeB.w) * .577350269;
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(z));
    return d * inverseScale;

#elif FRACTAL_KIND == KIND_ApollonianPacking

    // Точная знаковая дистанция до объединения касающихся сфер. Иерархия содержит
    // охватывающие сферы: если её нижняя граница дальше уже найденной поверхности,
    // целая ветка пропускается. Ближнего ребёнка посещаем первым.
    float best = 1e20;
    float4 nearestSphere = 0.0;
    int stack[16];
    int top = 0;
    stack[top++] = 0;
    [loop]
    while (top > 0)
    {
        int node = stack[--top];
        float4 bound = SphereTree[node];
        if (bound.w < 0.0) continue;
        float lower = length(p - bound.xyz) - bound.w;
        if (lower > best) continue;
        if (node >= 2047)
        {
            if (lower < best)
            {
                best = lower;
                nearestSphere = bound;
            }
            continue;
        }
        int left = node * 2 + 1;
        int right = left + 1;
        float4 a = SphereTree[left];
        float4 b = SphereTree[right];
        float da = a.w < 0.0 ? 1e20 : length(p - a.xyz) - a.w;
        float db = b.w < 0.0 ? 1e20 : length(p - b.xyz) - b.w;
        if (da < db)
        {
            if (db <= best) stack[top++] = right;
            if (da <= best) stack[top++] = left;
        }
        else
        {
            if (da <= best) stack[top++] = left;
            if (db <= best) stack[top++] = right;
        }
    }
    float sphereRadius = max(nearestSphere.w, 1e-5);
    trap = float4(sphereRadius * 2.0, MinAxis(nearestSphere.xyz),
                  max(0.0, log2(0.5 / sphereRadius)), sphereRadius);
    return best;

#elif FRACTAL_KIND == KIND_BurningShip || FRACTAL_KIND == KIND_BurningShipJulia

    // x — действительная часть, y и z — две мнимые координаты кватерниона.
    // При z = 0 кватернионная формула повторяет комплексный Burning Ship.
    float power = ShapeA.x;
    int formula = (int)ShapeA.y;
#if FRACTAL_KIND == KIND_BurningShipJulia
    float3 c = ShapeB.xyz;
    // Формула Хаббарда точна только при большом радиусе вылета. При радиусе 4 оценка
    // скачет на границах номера итерации вылета, оболочка выходит мелко-ступенчатой, и
    // нормали рисуют на ней полосатые узоры, меняющиеся с масштабом. Предел 2^(60/n)
    // держит |z|^n около 1e18: квадраты в length() ещё не переполняют float.
    float escapeRadius = exp2(60.0 / power);
#else
    float3 c = p;
    float escapeRadius = ShapeA.w;
#endif
    float3 z = p;
    float dr = 1.0;
    float r = length(z);
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        trapIndex = (float)i;
        r = length(z);
        trapRadius2 = min(trapRadius2, r * r);
        trapAxis = min(trapAxis, MinAxis(z));
        if (r > escapeRadius) break;

        // Все отражения сохраняют длину; производная степени ограничена n*r^(n-1).
        dr = power * pow(max(r, 1e-12), power - 1.0) * dr + 1.0;
        float3 folded = float3(abs(z.x), -abs(z.y),
            (formula == 1 || formula == 3) ? abs(z.z) : z.z);
        float zr = pow(r, power);
        if (formula < 2)
        {
            // Кватернионная степень: при z=0 это комплексная степень той же формулы.
            if (power == 2.0)
                z = float3(folded.x * folded.x - dot(folded.yz, folded.yz),
                    2.0 * folded.x * folded.y, 2.0 * folded.x * folded.z) + c;
            else
            {
                float imaginaryRadius = length(folded.yz);
                float angle = atan2(imaginaryRadius, folded.x) * power;
                float imaginaryScale = imaginaryRadius > 1e-8
                    ? zr * sin(angle) / imaginaryRadius : 0.0;
                z = float3(zr * cos(angle), folded.yz * imaginaryScale) + c;
            }
        }
        else
        {
            // Сферическая степень Мандельбульба после тех же отражений.
            float theta = acos(clamp(folded.z / max(r, 1e-12), -1.0, 1.0));
            float phi = atan2(folded.y, folded.x);
            float sinTheta = abs(sin(theta));
            float stretch = sinTheta > 1e-4
                ? abs(sin(theta * power)) / sinTheta : power;
            StepScale /= max(stretch, 1.0);
            theta *= power;
            phi *= power;
            z = zr * float3(sin(theta) * cos(phi), sin(theta) * sin(phi), cos(theta)) + c;
        }
    }
    r = length(z);
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, r);
    StepScale = formula < 2 ? 0.5 : max(min(StepScale, 0.5), BULB_STEP_FLOOR);
    // Множество Жюлиа здесь почти всегда пыль или плёнка без объёма, и раньше его
    // утолщал только допуск луча в долю пикселя: форма менялась с разрешением и рвалась
    // при приближении. Толщина ShapeA.z задаёт оболочку в единицах сцены, одну на любом
    // масштабе; у обычного корабля она 0.
    return 0.5 * log(max(r, 1.000001)) * r / max(dr, 1e-9) - ShapeA.z;

#elif FRACTAL_KIND == KIND_Phoenix

    // Кватернионный Phoenix. На плоскости p.z = 0 с вещественными C₁ и C₂
    // подалгебра (1, i) замкнута и даёт ту же рекурсию, что 2D Phoenix.
    float4 z = float4(p, 0.0);
    float4 previous = 0.0;
    float4 c1 = float4(ShapeB.xyz, 0.0);
    float4 c2 = float4(BoxInversion.xyz, 0.0);
    int power = (int)ShapeA.x;
    bool useLinearTerm = ShapeA.y > 0.5;
    float derivative = 1.0;
    float previousDerivative = 0.0;
    float c1Length = length(c1);
    float c2Length = length(c2);
    float r = length(z);
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        trapIndex = (float)i;
        trapRadius2 = min(trapRadius2, dot(z, z));
        trapAxis = min(trapAxis, MinAxis(z.xyz));
        if (r > ShapeA.w) break;

        float4 zPower = z;
        [loop]
        for (int exponent = 1; exponent < power; exponent++)
            zPower = QuaternionMultiply(zPower, z);

        float4 next = zPower + (useLinearTerm ? QuaternionMultiply(c1, z) : c1)
            + QuaternionMultiply(c2, previous);
        // Норма производной оператора по начальному q: рекурсия учитывает
        // зависимость от текущей и предыдущей итераций.
        float nextDerivative = (power * pow(r, power - 1.0) + (useLinearTerm ? c1Length : 0.0))
            * derivative + c2Length * previousDerivative;
        previous = z;
        z = next;
        previousDerivative = derivative;
        derivative = min(nextDerivative, 1e20);
        r = length(z);
    }
    trapRadius2 = min(trapRadius2, dot(z, z));
    trapAxis = min(trapAxis, MinAxis(z.xyz));
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, r);
    StepScale = 0.5;
    return 0.5 * log(max(r, 1.000001)) * r / max(derivative, 1e-9);

#elif FRACTAL_KIND == KIND_Tricomplex
    float4 cr = ShapeB, ci = BoxInversion;
    AddAxis((int)ShapeA.x, p.x, cr, ci);
    AddAxis((int)ShapeA.y, p.y, cr, ci);
    AddAxis((int)ShapeA.z, p.z, cr, ci);
    // For purely real slices M intersects the real line in [-2, 1/4].
    if (ShapeC.w > 0.5)
    {
        float4 planes = max(cr - 0.25, -2 - cr);
        trap = float4(length(cr), MinAxis(p), 0, length(p));
        return max(max(planes.x,planes.y),max(planes.z,planes.w)) * 0.57735027;
    }
    float4 x = 0, y = 0, dx = 0, dy = 0, r2 = 0;
    float estimate = 0;
    // Intersection of four Mandelbrot sets. Freeze escaped components independently.
    [loop] for (int k = 0; k < iterations; ++k)
    {
        bool4 active = r2 <= 256;
        float4 nextDx = 2 * (x * dx - y * dy) + 1;
        dy = active ? 2 * (x * dy + y * dx) : dy;
        dx = active ? nextDx : dx;
        float4 nextX = x*x - y*y + cr;
        y = active ? 2*x*y + ci : y;
        x = active ? nextX : x;
        r2 = x*x + y*y;
        float radius2 = max(max(r2.x,r2.y),max(r2.z,r2.w));
        trapRadius2 = min(trapRadius2, radius2);
        trapAxis = min(trapAxis, min(abs(x.x),abs(y.x)));
        trapIndex = (float)k;
        if (radius2 > 256 || k + 1 == iterations)
        {
            float4 de = 0.25 * log(max(r2,1)) * sqrt(r2 / max(dx*dx + dy*dy, 1e-20));
            de = r2 > 4 ? de : 0;
            estimate = max(max(de.x,de.y),max(de.z,de.w)) * 0.57735027;
            if (estimate > 0.002 || all(r2 > 256)) break;
        }
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, length(float4(x.xy,y.xy)));
    return estimate;
#elif FRACTAL_KIND == KIND_QuaternionJulia

    float bailout = ShapeA.w;
    float4 z = float4(p, ShapeC.x);
    if (BoxInversion.w > .5)
    {
        // Поворот всего аффинного среза, включая его смещение w. Константа C фиксирована в 4D.
        float3 co = cos(BoxInversion.xyz), si = sin(BoxInversion.xyz);
        z.xw = float2(co.x * z.x - si.x * z.w, si.x * z.x + co.x * z.w);
        z.yw = float2(co.y * z.y - si.y * z.w, si.y * z.y + co.y * z.w);
        z.zw = float2(co.z * z.z - si.z * z.w, si.z * z.z + co.z * z.w);
    }
    float4 c = ShapeB;
    float md2 = 1.0;
    float mz2 = dot(z, z);
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        trapIndex = (float)i;
        md2 *= 4.0 * mz2;
        z = QuaternionSquare(z) + c;
        mz2 = dot(z, z);
        trapRadius2 = min(trapRadius2, mz2);
        trapAxis = min(trapAxis, MinAxis(z.xyz));
        if (mz2 > bailout) break;
    }
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, sqrt(mz2));
    return 0.25 * sqrt(mz2 / max(md2, 1e-12)) * log(max(mz2, 1.000001));

#else

    float power = ShapeA.x;
    float bailout = ShapeA.w;
#if FRACTAL_KIND == KIND_Juliabulb
    float3 c = ShapeB.xyz;
#else
    float3 c = p;
#endif

    float3 z = p;
    float dr = 1.0;
    float r = length(z);
    [loop]
    for (int i = 0; i < iterations; i++)
    {
        trapIndex = (float)i;
        r = length(z);
        // Здесь копится сам радиус, а не его квадрат: до появления палитр цвет
        // Мандельбульба брался как sqrt(минимального радиуса), и корень ниже возвращает
        // ровно эту величину — иначе вид уже сохранённых кадров сместился бы.
        trapRadius2 = min(trapRadius2, r);
        trapAxis = min(trapAxis, MinAxis(z));
        if (r > bailout) break;

        float invR = 1.0 / max(r, 1e-12);
        float theta = acos(clamp(z.z * invR, -1.0, 1.0));
        float phi = atan2(z.y, z.x);
        // Вдоль параллели возведение в степень растягивает сильнее, чем по радиусу:
        // в sin(n·θ)/sin(θ) раз, у полюса почти в n. Оценка ниже этого не учитывает
        // и там завышена, поэтому луч шагает с запасом (см. StepScale).
        float sinTheta0 = abs(sin(theta));
        float stretch = sinTheta0 > 1e-4
            ? abs(sin(theta * power)) / sinTheta0
            : abs(power);
        StepScale /= max(stretch, 1.0);
        dr = pow(r, power - 1.0) * power * dr + 1.0;

        float zr = pow(r, power);
        theta *= power;
        phi *= power;
        float sinTheta = sin(theta);
        z = zr * float3(sinTheta * cos(phi), sinTheta * sin(phi), cos(theta)) + c;
    }
    r = length(z);
    trap = float4(sqrt(trapRadius2), trapAxis, trapIndex, r);
    StepScale = max(StepScale, BULB_STEP_FLOOR);
    return 0.5 * log(max(r, 1.000001)) * r / max(dr, 1e-9);

#endif
}

float3 EstimateNormal(float3 p, float epsilon)
{
#ifdef HAS_CUBE_CELL_TRACE
    if (UsesCubeCellTrace()) return CubeNormal;
#endif
#if FRACTAL_KIND == KIND_ImplicitSurface
    return ImplicitNormal(p, epsilon);
#endif
    float2 k = float2(1.0, -1.0);
#if FRACTAL_KIND == KIND_PeriodicSurfaces
    if (BoxInversion.z == 1.0)
        return normalize(k.xyy * PeriodicField(p + k.xyy * epsilon) +
            k.yyx * PeriodicField(p + k.yyx * epsilon) +
            k.yxy * PeriodicField(p + k.yxy * epsilon) +
            k.xxx * PeriodicField(p + k.xxx * epsilon));
#endif
    float4 trap;
    return normalize(
        k.xyy * Map(p + k.xyy * epsilon, trap) +
        k.yyx * Map(p + k.yyx * epsilon, trap) +
        k.yxy * Map(p + k.yxy * epsilon, trap) +
        k.xxx * Map(p + k.xxx * epsilon, trap));
}

float SoftShadow(float3 origin, float3 direction, float minDistance, float maxDistance, float sharpness)
{
#ifdef HAS_CUBE_CELL_TRACE
    if (UsesCubeCellTrace())
    {
        float distance; int steps; float4 trap;
        return TraceCubeCells(origin + direction * minDistance, direction, maxDistance, distance, steps, trap) ? .2 : 1;
    }
#endif
#ifdef HAS_SURFACE_TRACE
    float3 axis = normalize(cross(direction, abs(direction.y) < .9 ? float3(0,1,0) : float3(1,0,0)));
    float3 other = cross(direction, axis);
    float visibility = 0;
    [loop] for (int i = 0; i < 4; i++)
    {
        float angle = i * 1.5707963;
        float3 ray = normalize(direction + (cos(angle) * axis + sin(angle) * other) / (sharpness * 4));
        float distance; int steps; float4 trap; float3 normal;
        visibility += TraceParametric(origin + ray * minDistance, ray, maxDistance,
            distance, steps, trap, normal) ? .05 : .25;
    }
    return visibility;
#elif FRACTAL_KIND == KIND_ImplicitSurface
    float distance; int steps; float4 trap;
    return TraceImplicit(origin+direction*minDistance,direction,maxDistance,distance,steps,trap) ? .2 : 1;
#elif FRACTAL_KIND == KIND_Kleinian
    float3 tangent = normalize(cross(direction, abs(direction.y) < .9 ? float3(0,1,0) : float3(1,0,0)));
    float3 bitangent = cross(direction, tangent);
    float visibility = 0;
    [unroll] for (int sample = 0; sample < 4; sample++)
    {
        float2 offset = float2((sample & 1) == 0 ? -1 : 1, (sample & 2) == 0 ? -1 : 1) / max(sharpness, 1);
        float3 ray = normalize(direction + tangent * offset.x + bitangent * offset.y);
        float distance; int steps; float4 trap;
        visibility += TraceKleinian(origin + ray * minDistance, ray, maxDistance, distance, steps, trap) ? 0 : .25;
    }
    return visibility;
#elif (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    float distance; int steps; float4 trap;
    float3 axis = normalize(cross(direction, abs(direction.y) < .9 ? float3(0,1,0) : float3(1,0,0)));
    float3 other = cross(direction, axis);
    float visibility = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float angle = i * 1.5707963;
        float3 ray = normalize(direction + (cos(angle) * axis + sin(angle) * other) / (sharpness * 4));
        visibility += TraceLSystem(origin + ray * minDistance, ray, maxDistance, distance, steps, trap) ? 0 : .25;
    }
    return visibility;
#else
#if FRACTAL_KIND == KIND_Terrain
    float distance;
    int steps;
    float3 axis = normalize(cross(direction, abs(direction.y) < 0.9 ? float3(0,1,0) : float3(1,0,0)));
    float3 other = cross(direction, axis);
    float visibility = 0.0;
    [unroll]
    for (int sampleIndex = 0; sampleIndex < 4; sampleIndex++)
    {
        float angle = sampleIndex * 1.5707963;
        float3 ray = normalize(direction + (cos(angle) * axis + sin(angle) * other) / (sharpness * 4.0));
        visibility += TraceTerrain(origin + ray * minDistance, ray, maxDistance, distance, steps) ? 0.0 : 0.25;
    }
    return visibility;
#else
    float result = 1.0;
    float travelled = minDistance;
    float4 trap;
    [loop]
    for (int i = 0; i < 48; i++)
    {
        float stepDistance = Map(origin + direction * travelled, trap);
        result = min(result, sharpness * stepDistance / travelled);
        travelled += clamp(stepDistance, minDistance, 0.25);
        if (result < 0.004 || travelled > maxDistance) break;
    }
    return saturate(result);
#endif
#endif
}

// unit — масштаб сцены вокруг точки: в стартовом виде 1, при приближении меньше. Иначе
// смещения в мировых единицах накрывали бы сразу много мелких деталей, и затенение
// расплывалось пятнами, не повторяя рельеф.
float Occlusion(float3 p, float3 normal, float unit)
{
#ifdef HAS_SURFACE_TRACE
    float3 axis = normalize(cross(normal, abs(normal.y) < .9 ? float3(0,1,0) : float3(1,0,0)));
    float3 other = cross(normal, axis);
    float limit = .18 * unit;
    float occluded = 0;
    [loop] for (int i = 0; i < 3; i++)
    {
        float angle = i * 2.0943951;
        float3 ray = normalize(normal + cos(angle) * axis + sin(angle) * other);
        float distance; int steps; float4 trap; float3 hitNormal;
        if (TraceParametric(p + normal * (.001 * unit), ray, limit, distance, steps, trap, hitNormal))
            occluded += 1 - distance / limit;
    }
    return 1 - occluded / 3;
#else
    float occluded = 0.0;
    float weight = 1.0;
    float4 trap;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float offset = (0.01 + 0.12 * float(i) / 4.0) * unit;
        occluded += (offset - Map(p + normal * offset, trap)) / unit * weight;
        weight *= 0.75;
    }
    return saturate(1.0 - 3.0 * occluded);
#endif
}

// Цвет по положению на градиенте. Повтор «отражать» со смягчением краёв — это ровно та
// окраска, которая рисовалась до появления палитр, поэтому старые виды не меняются.
float3 SamplePalette(float value, int repeat)
{
    int count = clamp((int)PaletteInfo.x, 1, 16);
    bool ring = repeat == 1;

    float t;
    if (ring)
    {
        t = frac(value);
    }
    else if (repeat == 2)
    {
        t = 1.0 - abs(2.0 * frac(value) - 1.0);
        t = t * t * (3.0 - 2.0 * t);
    }
    else
    {
        t = saturate(value);
    }
    t = pow(saturate(t), max(PaletteInfo.w, 1e-3));

    if (count == 1) return Palette[0].rgb;
    if (PaletteInfo.z > 0.5)
    {
        int band = clamp((int)(t * count), 0, count - 1);
        return Palette[band].rgb;
    }
    if (ring)
    {
        float scaled = t * count;
        int low = clamp((int)scaled, 0, count - 1);
        int high = low + 1 == count ? 0 : low + 1;
        return lerp(Palette[low].rgb, Palette[high].rgb, saturate(scaled - (float)low));
    }
    float span = t * (count - 1);
    int first = clamp((int)span, 0, count - 2);
    return lerp(Palette[first].rgb, Palette[first + 1].rgb, saturate(span - (float)first));
}

float3 SamplePalette(float value)
{
    return SamplePalette(value, (int)PaletteInfo.y);
}

float3 SkyAt(float3 direction)
{
    return lerp(BackgroundBottom.rgb, BackgroundTop.rgb, saturate(direction.y * 0.5 + 0.5));
}

// Во сколько раз местный масштаб сцены меньше стартового: расстояние от камеры до
// ближайшей поверхности против того же расстояния из стартового вида. Оно меняется
// плавно вместе с камерой и не зависит от того, над какой точкой курсор был при
// последнем щелчке колеса (раньше шкала шла от глубины точки наблюдения и то
// схлопывала туман до стенки перед камерой, то снова раскрывала). Сжатие начинается,
// когда камера вдвое ближе к поверхности, чем в стартовом виде: при облёте на прежнем
// расстоянии выступы фигуры не нагоняют туман.
float ViewScale()
{
#if FRACTAL_KIND == KIND_Terrain || defined(HAS_SURFACE_TRACE)
    // Ландшафт не самоподобен, а высота над рельефом скачет при каждом облёте холма:
    // туман у него всегда на заданной дальности.
    return 1.0;
#endif
    float4 trap;
    float home = Map(HomeCamera.xyz, trap);
    float here = Map(CameraPosition.xyz, trap);
#if FRACTAL_KIND == KIND_PeriodicSurfaces
    here = abs(here);
#endif
    return clamp(2.0 * max(here, 0.0) / max(home, 1e-9), 1e-6, 1.0);
}

// Шкала тумана и окраски по глубине: заданная дальность, сжатая при приближении.
// Иначе у самоподобной фигуры весь кадр съезжал бы к началу палитры, а туман пропадал.
// Сжимается она медленнее вида, как корень из масштаба: внутри полости ближайшая стенка
// гораздо ближе того, что видно вглубь, и пропорциональное сжатие топило в тумане всё,
// кроме неё.
float DepthSpan(float viewScale)
{
    return max(March.z * sqrt(viewScale), 1e-6);
}

// Цвет поверхности до освещения. Каждый источник приводится к величине порядка единицы,
// чтобы масштаб и сдвиг окраски означали примерно одно и то же во всех режимах.
float3 SurfaceAlbedo(
    float3 normal, float4 trap, float travelled, float3 surfacePoint,
    float3 rayDirection, float occlusion, float stepsRatio, float depthSpan)
{
    int mode = (int)Flags.x;
    if (mode == 0) return Surface.rgb;
    if (mode == 1) return abs(normal);

    float value;
#if FRACTAL_KIND == KIND_Terrain
    // Normal may face the underside; slope is independent of camera and lighting.
    if (mode == 2) value = acos(saturate(abs(normal.y))) * (2.0 / 3.14159265359);
#else
    if (mode == 2) value = trap.x;
#endif
    else if (mode == 3) value = travelled / depthSpan * 6.0;
#if FRACTAL_KIND == KIND_ParametricSurface
    else if (mode == 4) value = trap.y;
#else
    else if (mode == 4) value = trap.y * 3.0;
#endif
    else if (mode == 5) value = trap.z / max(March.w - 1.0, 1.0);
    else if (mode == 6) value = log(1.0 + trap.w) * 0.5;
#if FRACTAL_KIND == KIND_Terrain
    else if (mode == 7) value = surfacePoint.y / max(ShapeA.y, 1e-6);
#else
    else if (mode == 7) value = surfacePoint.y;
#endif
    else if (mode == 8) value = 1.0 - occlusion;
    else if (mode == 9) value = 1.0 - saturate(dot(normal, -rayDirection));
    else value = stepsRatio;

    return SamplePalette(value * ShapeC.y + ShapeC.z);
}

// Зонд возвращает число, а не цвет: байты float укладываются в цель B8G8R8A8_UNorm
// без потерь (значение n/255 квантуется ровно в n), поэтому ЦП читает их как float.
float4 PackFloat(float value)
{
    uint bits = asuint(value);
    return float4((bits >> 16) & 255, (bits >> 8) & 255, bits & 255, (bits >> 24) & 255) / 255.0;
}

float3 LinearToSrgb(float3 color)
{
    color = saturate(color);
    float3 low = color * 12.92;
    float3 high = 1.055 * pow(max(color, 1e-8), 1.0 / 2.4) - 0.055;
    return lerp(low, high, step(0.0031308, color));
}

// Один дополнительный луч: отражение соседней поверхности без рекурсии.
float3 MirrorReflection(float3 surfacePoint, float3 normal, float3 incoming,
                        float epsilon, float pixelRadius, float depthSpan)
{
    float3 reflected = normalize(reflect(incoming, normal));
    float offset = max(epsilon * 8.0, 1e-7);
    float3 origin = surfacePoint + normal * offset;
    float distance = 0.0;
    float4 reflectedTrap = 0.0;
    int steps = 0;
    bool hit = false;
#if FRACTAL_KIND == KIND_Terrain
    hit = TraceTerrain(origin, reflected, March.z, distance, steps);
#elif defined(HAS_SURFACE_TRACE)
    float3 reflectedNormal;
    hit = TraceParametric(origin, reflected, March.z, distance, steps, reflectedTrap, reflectedNormal);
#elif (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    hit = TraceLSystem(origin, reflected, March.z, distance, steps, reflectedTrap);
#elif FRACTAL_KIND == KIND_ImplicitSurface
    hit = TraceImplicit(origin, reflected, March.z, distance, steps, reflectedTrap);
#else
#ifdef HAS_CUBE_CELL_TRACE
    if (UsesCubeCellTrace())
        hit = TraceCubeCells(origin, reflected, March.z, distance, steps, reflectedTrap);
    else
    {
#endif
    int limit = min((int)March.x, 128);
    [loop]
    for (int i = 0; i < limit; i++)
    {
        float3 samplePoint = origin + reflected * distance;
        float4 stepTrap;
        float separation = Map(samplePoint, stepTrap);
        float tolerance = max(pixelRadius * (distance + offset), epsilon);
        steps = i + 1;
        if (separation < tolerance)
        {
            hit = true;
            reflectedTrap = stepTrap;
            break;
        }
        distance += max(separation * StepScale, tolerance);
        if (distance > March.z) break;
    }
#ifdef HAS_CUBE_CELL_TRACE
    }
#endif
#endif
    if (!hit)
    {
        // Ушедший в небо луч видит и лампу, как у металла: сам луч уже проверил, что
        // фигура её не заслоняет. Без неё тёмное небо, тонированное окраской, гасило
        // зеркальную фигуру почти до фона.
        float sheen = saturate(dot(reflected, Light.xyz));
        return SkyAt(reflected) * 2.0 +
            LightColor.rgb * (pow(sheen, 128.0) * 5.0 + pow(sheen, 6.0) * 0.45);
    }

    float3 hitPoint = origin + reflected * distance;
#if FRACTAL_KIND == KIND_Terrain
    float2 slope;
    TerrainHeight(hitPoint.xz, slope);
    float3 reflectedNormal = normalize(float3(-slope.x, 1.0, -slope.y));
    if (dot(reflectedNormal, reflected) > 0.0) reflectedNormal = -reflectedNormal;
    float stepsRatio = saturate((float)steps / max(2.0 * (ShapeA.z - 1.0), 1.0));
#elif defined(HAS_SURFACE_TRACE)
    float stepsRatio = saturate(steps / 128.0);
#else
    float3 reflectedNormal = EstimateNormal(hitPoint, max(epsilon, 1e-6));
    float stepsRatio = saturate((float)steps / max(March.x, 1.0));
#endif
    float3 albedo = SurfaceAlbedo(reflectedNormal, reflectedTrap,
        distance, hitPoint, reflected, 1.0, stepsRatio, depthSpan);
#if FRACTAL_KIND == KIND_DoyleSpirals3D
    albedo = DoyleSelectionAlbedo(albedo, reflectedTrap.z);
#endif
    float diffuse = saturate(dot(reflectedNormal, Light.xyz));
    float3 lit = albedo * (Flags.w * 0.7 + diffuse * LightColor.rgb);
    return lerp(lit, SkyAt(reflected), saturate(distance / depthSpan));
}

#if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
float MarkerDistance(float3 origin, float3 direction)
{
    if (PickerMarker.w <= 0.0) return -1.0;
    float3 relative = origin - PickerMarker.xyz;
    float along = dot(relative, direction);
    float discriminant = along * along - dot(relative, relative) + PickerMarker.w * PickerMarker.w;
    if (discriminant < 0.0) return -1.0;
    float nearSide = -along - sqrt(discriminant);
    return nearSide > 0.0 ? nearSide : -1.0;
}

float4 ShadeMarker(float3 origin, float3 direction, float distance)
{
    float3 normal = normalize(origin + direction * distance - PickerMarker.xyz);
    float3 key = normalize(CameraUp.xyz - CameraRight.xyz * 0.55 - direction * 0.8);
    float diffuse = saturate(dot(normal, key));
    float glint = pow(saturate(dot(normal, normalize(key - direction))), 28.0);
    float rim = pow(1.0 - saturate(dot(normal, -direction)), 3.0);
    float3 green = float3(0.025, 0.55, 0.07) * (0.28 + diffuse * 1.15) +
                   glint * float3(0.7, 1.0, 0.55) * 0.65 + rim * float3(0.03, 0.20, 0.02);
    return float4(LinearToSrgb(green), 1.0);
}
#endif

// Своё освещение режима (гиперболические соты).
#include "@ModeRendering"
float4 PSMain(PSInput input) : SV_TARGET
{
    float2 pixel = input.position.xy + Resolution.zw;
    // По вертикали кадр занимает ровно ±1, поэтому масштаб поля зрения 1/tg(FOV/2)
    // задаёт именно заданный угол обзора.
    float2 plane = (pixel - 0.5 * Resolution.xy) / (0.5 * Resolution.y);
    plane.y = -plane.y;

    float3 rayDirection = normalize(
        CameraForward.xyz * CameraPosition.w + CameraRight.xyz * plane.x + CameraUp.xyz * plane.y);
    float3 rayOrigin = CameraPosition.xyz;

#if FRACTAL_KIND == KIND_HyperbolicHoneycomb
    return RenderHyperbolic(rayOrigin,rayDirection,2*March.y/max(Resolution.y*CameraPosition.w,1));
#endif

#if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
    float markerDistance = Probe.x < 0.5 ? MarkerDistance(rayOrigin, rayDirection) : -1.0;
#endif

    float pixelRadius = 2.0 * March.y / max(Resolution.y * CameraPosition.w, 1.0);
    int maxSteps = (int)March.x;
    float maxDistance = March.z;
    float entryDistance = 0.0;
    float shadeOrigin = 0.0;

    // Начинаем трассировку у области фрактала: оценка расстояния далеко от него
    // может перескочить переднюю поверхность, а фиксированная дальность — обрезать её.
#if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
    float radius = ShapeA.w;
#elif FRACTAL_KIND == KIND_Juliabulb
    float radius = max(ShapeA.w, length(ShapeB.xyz) + 2.0);
#elif FRACTAL_KIND == KIND_Kleinian
    float radius = ShapeA.x;
#elif FRACTAL_KIND == KIND_AntoineNecklace || FRACTAL_KIND == KIND_SierpinskiDodecahedron
    float radius = ShapeA.x;
#elif FRACTAL_KIND == KIND_Mandelbox
    // После кубической свёртки p превращается в -p + delta, |delta| <= 2*sqrt(3)*limit.
    // При scale != 1 за этой сферой первая итерация превышает радиус вылета.
    float foldReach = 1.7320508 * ShapeA.z;
    float radius = max(2.0 * foldReach + 1.0,
        (2.0 * abs(ShapeA.x) * foldReach + sqrt(ShapeA.w)) /
        max(abs(1.0 - ShapeA.x), 0.05));
#elif FRACTAL_KIND == KIND_BulbBoxHybrid
    // Как у Мандельбокса, только радиус вылета гибрид сравнивает с самим |z|, а не с |z|².
    float foldReach = 1.7320508 * ShapeA.z;
    float radius = max(6.0,
        (2.0 * abs(ShapeB.x) * foldReach + ShapeA.w) /
        max(abs(1.0 - ShapeB.x), 0.05));
#elif FRACTAL_KIND == KIND_MengerSponge || FRACTAL_KIND == KIND_SierpinskiTetrahedron || FRACTAL_KIND == KIND_Vicsek || FRACTAL_KIND == KIND_CantorDust || FRACTAL_KIND == KIND_JerusalemCube
    float radius = 1.7320508; // Куб [-1, 1]^3 и его вписанный тетраэдр.
#elif FRACTAL_KIND == KIND_BurningShip
    float radius = 2.5; // Для степеней n >= 2 при |c| > 2 орбита уходит.
#elif FRACTAL_KIND == KIND_Phoenix
    float radius = max(ShapeA.w, length(ShapeB.xyz) + length(BoxInversion.xyz) + 2.0);
#elif FRACTAL_KIND == KIND_BurningShipJulia
    // Отражения и степень сохраняют |z|ⁿ, поэтому за |C| + 2 орбита уходит; плюс оболочка.
    float radius = length(ShapeB.xyz) + 2.0 + ShapeA.z;
#elif FRACTAL_KIND == KIND_Terrain
    float radius = length(float2(ShapeA.x * 0.707107, ShapeA.y));
#elif FRACTAL_KIND == KIND_ApollonianPacking
    float radius = 1.112373;
#elif (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    float radius = 1.732051;
#if FRACTAL_KIND == KIND_ForceGraph
    radius = ShapeA.x;
#endif
#if FRACTAL_KIND == KIND_AbcFlow
    radius += .12; // largest particle radius beyond a periodic corner
#endif
#elif FRACTAL_KIND == KIND_Polytope4D || defined(HAS_SURFACE_TRACE)
    float radius = ShapeA.x;
#elif FRACTAL_KIND == KIND_Hopf
    float radius = ShapeA.x;
#elif FRACTAL_KIND == KIND_PeriodicSurfaces || FRACTAL_KIND == KIND_ImplicitSurface
    float radius = 1.7320508;
#else
    float radius = max(sqrt(ShapeA.w), length(ShapeB) + 2.0);
#endif

#if FRACTAL_KIND == KIND_Mandelbox
    // При scale ~= 1 множество может не иметь конечной границы.
    if (abs(1.0 - ShapeA.x) >= 0.05)
    {
#elif FRACTAL_KIND == KIND_BulbBoxHybrid
    // При масштабе бокса около 1 некоторые чередования имеют неограниченные орбиты.
    if (HybridInfo.x == 0 && abs(1.0 - ShapeB.x) >= 0.05)
    {
#endif
    // Сфера описана вплотную: вершины губки и тетраэдра лежат ровно на ней. Луч же
    // засчитывает попадание, не дойдя до поверхности порога в долю пикселя, да и float
    // округляет — без запаса лучи к вершинам уходили в фон и срезали уголки.
    float bound = radius * 1.001 + 2.0 * pixelRadius * (length(rayOrigin) + radius);
    float closest = -dot(rayOrigin, rayDirection);
    float3 closestPoint = rayOrigin + rayDirection * closest;
    float distanceSquared = dot(closestPoint, closestPoint);
    if (distanceSquared > bound * bound)
    {
    #if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
        if (markerDistance > 0.0) return ShadeMarker(rayOrigin, rayDirection, markerDistance);
    #endif
        return Probe.x > 0.5 ? PackFloat(-1.0) : float4(LinearToSrgb(SkyAt(rayDirection)), 1.0);
    }

    float halfChord = sqrt(max(bound * bound - distanceSquared, 0.0));
    if (closest + halfChord < 0.0)
    {
    #if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
        if (markerDistance > 0.0) return ShadeMarker(rayOrigin, rayDirection, markerDistance);
    #endif
        return Probe.x > 0.5 ? PackFloat(-1.0) : float4(LinearToSrgb(SkyAt(rayDirection)), 1.0);
    }
    entryDistance = max(0.0, closest - halfChord);
    // Туман и окраска по глубине меряются от камеры, пока она не дальше трёх радиусов
    // сферы: это привычный вид. Дальше точка отсчёта едет вслед за камерой, и отъезд
    // не красит фигуру в конец палитры и не топит её в тумане. Сдвиг непрерывен по
    // положению камеры и одинаков для всех лучей кадра, поэтому цвет не скачет.
    shadeOrigin = max(0.0, length(rayOrigin) - 3.0 * radius);
    // Пользовательская дальность остаётся минимумом, но не обрезает фигуру
    // только из-за того, что камера отъехала от неё.
    maxDistance = max(maxDistance, closest + halfChord);
#if FRACTAL_KIND == KIND_Mandelbox || FRACTAL_KIND == KIND_BulbBoxHybrid
    }
#endif

    int style = (int)Style.x;
#ifdef HAS_SURFACE_TRACE
    if (style == 3 || style == 4) style = 0;
#endif
    float strength = max(Style.y, 0.0);
    bool volumetric = style == 3 || style == 4;
    // Плотность рисует фигуру насквозь, но зонду по-прежнему нужно первое попадание:
    // от него считается шаг движения камеры.
    bool pierce = style == 4 && Probe.x < 0.5;

    float travelled = entryDistance;
    float4 trap = 0.0;
    float epsilon = 1e-6;
    float proximity = 0.0;
    int usedSteps = 0;
    bool hit = false;
    // Ближайший подход луча к поверхности в долях пикселя: если шаги кончились раньше,
    // чем луч сошёлся или ушёл за дальность, берём эту точку, а не рисуем фон.
    float bestRatio = 1e20;
    float bestTravelled = travelled;
    float4 bestTrap = 0.0;
    bool exhausted = true;

#if FRACTAL_KIND == KIND_Terrain
    hit = TraceTerrain(rayOrigin, rayDirection, maxDistance, travelled, usedSteps);
    exhausted = false;
    epsilon = max(pixelRadius * travelled * 0.1, 1e-6);
#elif defined(HAS_SURFACE_TRACE)
    float3 normal;
    hit = TraceParametric(rayOrigin, rayDirection, maxDistance, travelled, usedSteps, trap, normal);
    exhausted = false;
    epsilon = max(pixelRadius * travelled * .05, 1e-6);
#elif FRACTAL_KIND == KIND_ImplicitSurface
    hit = TraceImplicit(rayOrigin, rayDirection, maxDistance, travelled, usedSteps, trap);
    exhausted = false;
    epsilon = max(pixelRadius * travelled * .15, 2e-6);
    if(hit && volumetric)
        proximity = .04/max(abs(dot(ImplicitNormal(rayOrigin+rayDirection*travelled,epsilon),rayDirection)),.1);
#elif FRACTAL_KIND == KIND_Kleinian
    hit = TraceKleinian(rayOrigin, rayDirection, maxDistance, travelled, usedSteps, trap);
    exhausted = false;
    epsilon = max(pixelRadius * travelled * .05, 1e-7);
    if (hit && volumetric)
        proximity = .04 / max(abs(dot(EstimateNormal(rayOrigin + rayDirection * travelled, epsilon), rayDirection)), .1);
#else
#ifdef HAS_CUBE_CELL_TRACE
    if (UsesCubeCellTrace())
    {
        hit = TraceCubeCells(rayOrigin, rayDirection, maxDistance, travelled, usedSteps, trap);
        exhausted = false;
        epsilon = max(pixelRadius * travelled * .05, 1e-7);
        if (hit && volumetric) proximity = .04 / max(abs(dot(CubeNormal, rayDirection)), .1);
    }
    else
    {
#endif
#if (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    if (!volumetric || Probe.x > .5)
    {
        hit = TraceLSystem(rayOrigin, rayDirection, maxDistance, travelled, usedSteps, trap);
        exhausted = false;
        epsilon = max(pixelRadius * travelled * .05, 1e-7);
    }
    else
    {
#endif
    [loop]
    for (int i = 0; i < maxSteps; i++)
    {
        float4 stepTrap;
        float3 samplePoint = rayOrigin + rayDirection * travelled;
        float stepDistance = Map(samplePoint, stepTrap);
    #if FRACTAL_KIND == KIND_PeriodicSurfaces || FRACTAL_KIND == KIND_AntoineNecklace || FRACTAL_KIND == KIND_SierpinskiDodecahedron
        // A camera inside a filled region must trace its exit, not hit at distance zero.
        stepDistance = abs(stepDistance);
    #endif
        epsilon = max(pixelRadius * travelled, 1e-7);
        usedSteps = i + 1;
        float ratio = stepDistance / epsilon;
        if (ratio < bestRatio)
        {
            bestRatio = ratio;
            bestTravelled = travelled;
            bestTrap = stepTrap;
        }
        // Во второй половине лимита запас плавно снимается: иначе луч, ползущий вдоль
        // поверхности у полюса, тратил бы все шаги и оставлял на её месте чёрную щель.
        float relax = saturate(2.0 * (float)i / max((float)maxSteps, 1.0) - 1.0);
        float safeStep = max(stepDistance * lerp(StepScale, 1.0, relax), epsilon);
        float advance = stepDistance < epsilon ? max(epsilon * 2.0, stepDistance) : safeStep;
        // Близость копится с весом пройденного пути, а не по числу шагов: иначе луч,
        // застрявший у поверхности, за пару кадров насыщал бы яркость до белого.
        if (volumetric) proximity += exp(-abs(stepDistance) * 22.0) * advance;
        if (stepDistance < epsilon && !pierce)
        {
            trap = stepTrap;
            hit = true;
            break;
        }
        travelled += advance;
        if (travelled > maxDistance)
        {
            exhausted = false;
            break;
        }
    }
#if (FRACTAL_KIND == KIND_LSystem3D || FRACTAL_KIND == KIND_AbcFlow || FRACTAL_KIND == KIND_ForceGraph)
    }
#endif
#ifdef HAS_CUBE_CELL_TRACE
    }
#endif
#endif

    // Касательный луч и луч в узкой щели тратят все шаги у самой поверхности.
    // Фон на их месте выглядел бы чёрной дырой, поэтому, если луч подходил к поверхности
    // ближе нескольких пикселей, считаем попаданием ближайшую точку (Enhanced Sphere Tracing).
    float exhaustedHitRatio =
#if FRACTAL_KIND == KIND_BulbBoxHybrid
        1.25;
#else
        16.0;
#endif
    if (!hit && !pierce && exhausted && bestRatio < exhaustedHitRatio)
    {
        hit = true;
        travelled = bestTravelled;
        trap = bestTrap;
    }

    if (Probe.x > 0.5) return PackFloat(hit ? travelled : -1.0);

#if FRACTAL_KIND == KIND_Mandelbulb || FRACTAL_KIND == KIND_BurningShip
    if (markerDistance > 0.0 && (!hit || markerDistance < travelled))
        return ShadeMarker(rayOrigin, rayDirection, markerDistance);
#endif

    float3 sky = SkyAt(rayDirection);
#if FRACTAL_KIND == KIND_Terrain
    float stepsRatio = saturate((float)usedSteps / max(2.0 * (ShapeA.z - 1.0), 1.0));
#elif defined(HAS_SURFACE_TRACE)
    float stepsRatio = saturate(usedSteps / 128.0);
#else
    float stepsRatio = saturate((float)usedSteps / max((float)maxSteps, 1.0));
#endif
    // Туман, глубина и накопленная близость нормируются на заданную дальность, а не на
    // рабочий предел луча: тот растёт при отъезде камеры, и фигура меняла бы цвет от
    // одного лишь расстояния до неё.
    float traceSpan = max(March.z, 1e-3);
    float shadeDepth = travelled - shadeOrigin;

    if (style == 4)
    {
        // Накопленный путь соотносится с заданной дальностью, иначе крупная фигура
        // (Мандельбокс стоит в сотне единиц) насыщала бы плотность до сплошного пятна.
        float density = saturate(proximity / traceSpan * 12.0 * max(strength, 1e-3));
        float3 tint = SamplePalette(density * ShapeC.y + ShapeC.z, 0);
        return float4(LinearToSrgb(lerp(sky, tint, density)), 1.0);
    }

    float glow = style == 3
        ? saturate(proximity / traceSpan * 10.0 * strength)
        : 0.0;
    float3 glowTint = style == 3 ? SamplePalette(glow * ShapeC.y + ShapeC.z, 0) : 0.0;

    if (!hit) return float4(LinearToSrgb(sky + glowTint * glow), 1.0);

    float3 surfacePoint = rayOrigin + rayDirection * travelled;
#if FRACTAL_KIND == KIND_Terrain
    float2 terrainSlope;
    TerrainHeight(surfacePoint.xz, terrainSlope);
    float3 normal = normalize(float3(-terrainSlope.x, 1.0, -terrainSlope.y));
    if (dot(normal, rayDirection) > 0) normal = -normal;
#elif !defined(HAS_SURFACE_TRACE)
    float3 normal = EstimateNormal(surfacePoint, max(epsilon, 1e-6));
#if FRACTAL_KIND == KIND_PeriodicSurfaces || FRACTAL_KIND == KIND_ImplicitSurface || FRACTAL_KIND == KIND_SierpinskiDodecahedron
    if (dot(normal, rayDirection) > 0) normal = -normal;
#endif
#endif
    float3 lightDirection = Light.xyz;
    float3 lightTint = LightColor.rgb;

    float diffuse = saturate(dot(normal, lightDirection));
    float shadow = 1.0;
    if (Flags.y > 0.0 && diffuse > 0.0)
    {
        shadow = SoftShadow(surfacePoint + normal * epsilon * 4.0, lightDirection,
            max(epsilon * 8.0, 1e-5), maxDistance * 0.5, Flags.y);
    }

    float viewScale = ViewScale();
    float depthSpan = DepthSpan(viewScale);
    float occlusion = 1.0;
    if (Flags.z > 0.5)
    {
        // Далёкая от камеры точка крупнее пикселя не мельчит: там смещения ограничены
        // снизу размером пикселя, а сверху — прежним стартовым масштабом.
        float occlusionUnit = min(max(viewScale, epsilon * 20.0), 1.0);
        occlusion = lerp(1.0, Occlusion(surfacePoint, normal, occlusionUnit), saturate(Surface.a));
    }

    // Фоновый свет либо остаётся нейтральным, либо забирает цвет неба над точкой.
    float3 ambientTint = lerp(float3(1.0, 1.0, 1.0), SkyAt(normal) * 3.0, saturate(Style.z));
    float3 ambient = Flags.w * ambientTint;
    float3 albedo = SurfaceAlbedo(
        normal, trap, shadeDepth, surfacePoint, rayDirection, occlusion, stepsRatio, depthSpan);
#if FRACTAL_KIND == KIND_DoyleSpirals3D
    albedo = DoyleSelectionAlbedo(albedo, trap.z);
#endif
    float3 halfVector = normalize(lightDirection - rayDirection);
    float specular = Light.w * pow(saturate(dot(normal, halfVector)), 32.0) * shadow;

    float3 color;
    if (style == 1)
    {
        // Глина: свет обёрнут вокруг фигуры, блика нет, складки затенены сильнее.
        float wrapped = saturate(dot(normal, lightDirection) * 0.5 + 0.5);
        color = albedo * (ambient * 0.8 + wrapped * shadow * lightTint) * occlusion * occlusion;
    }
    else if (style == 2)
    {
        // Металл: в поверхности отражается небо, поверх него — жёсткий блик от лампы.
        float3 reflected = reflect(rayDirection, normal);
        float fresnel = pow(1.0 - saturate(dot(normal, -rayDirection)), 5.0);
        float sheen = saturate(dot(reflected, lightDirection));
        float3 environment = SkyAt(reflected) * 2.0 +
            lightTint * (pow(sheen, 128.0) * 5.0 + pow(sheen, 6.0) * 0.45);
        color = albedo * (ambient + diffuse * shadow * lightTint * 0.25) * occlusion * 0.6 +
            albedo * environment * lerp(0.35, 1.0, fresnel) * shadow * strength;
    }
    else if (style == 5)
    {
        // Студийный свет: освещение берётся от нормали в осях камеры, поэтому фигура
        // одинаково читается с любой стороны и не зависит от положения лампы.
        float2 screenNormal = float2(dot(normal, CameraRight.xyz), dot(normal, CameraUp.xyz));
        float key = saturate(dot(screenNormal, normalize(float2(-0.55, 0.62))) * 0.6 + 0.55);
        float fill = saturate(dot(screenNormal, normalize(float2(0.7, -0.3))) * 0.5 + 0.5) * 0.25;
        float rim = pow(saturate(length(screenNormal)), 6.0) * 0.55 * strength;
        color = albedo * (key + fill + Flags.w * 0.3) * occlusion + rim * lightTint;
    }
    else if (style == 6)
    {
        // Контурный: свет квантуется ступенями, силуэт обводится тёмной каймой.
        float levels = max(2.0, floor(2.0 + strength * 2.0));
        float lit = floor(saturate(diffuse * shadow) * levels) / max(levels - 1.0, 1.0);
        float edge = 1.0 - smoothstep(0.12, 0.42, saturate(dot(normal, -rayDirection)));
        color = albedo * (ambient + lit * lightTint) * occlusion * (1.0 - edge);
    }
    else if (style == 7)
    {
        // Просвечивание: свет, пришедший с изнанки, тем заметнее, чем тоньше место.
        float thickness = pow(saturate(occlusion), 3.0);
        float back = pow(saturate(dot(-normal, lightDirection)) * 0.6 + 0.4, 2.0);
        color = albedo * (ambient + diffuse * shadow * lightTint * 0.6) * occlusion +
            albedo * back * thickness * strength * lightTint * 2.5 + specular * lightTint;
    }
    else if (style == 8)
    {
        float3 reflected = MirrorReflection(surfacePoint, normal, rayDirection,
            epsilon, pixelRadius, depthSpan);
        float3 baseColor = albedo * (ambient + diffuse * shadow * lightTint) * occlusion +
            specular * lightTint;
        color = lerp(baseColor, reflected * albedo, saturate(strength));
    }
    else
    {
        color = albedo * (ambient + diffuse * shadow * lightTint) * occlusion + specular * lightTint;
    }

    if (style == 3) color += glowTint * glow * 1.2;
#if FRACTAL_KIND == KIND_ParametricSurface
    color *= 1 - .72 * ParametricGrid(trap.xy);
#endif

#if FRACTAL_KIND == KIND_ForceGraph
    color *= trap.w;
#endif
    color = lerp(color, sky, saturate(shadeDepth / depthSpan));
    return float4(LinearToSrgb(color), 1.0);
}
