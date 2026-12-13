st14-sector-troopers-won = Десант зачистил сектор: улей уничтожен.
st14-sector-hive-won = Улей удержал сектор: десант уничтожен.

st14-sector-template-command-description = Создаёт пустую карту сектора 200×200 с бурей по краю, высадкой слева и ульем справа и сохраняет её в папку данных сервера.
st14-sector-template-command-help = Использование: st14_sector_template [путь] [тайл]. По умолчанию /st14_sector_template.yml и ST14FloorDunes.
st14-sector-template-command-no-tile = Нет тайла { $tile }.
st14-sector-template-command-failed = Не удалось сохранить { $path }.
st14-sector-template-command-done = Шаблон сектора сохранён: { $path }.

ent-ST14SpawnPointEngineer = инженер
ent-ST14SectorQueenSlot = место королевы
    .desc = Здесь в начале раунда может появиться королева улья.

st14-sector-gate-closed = Сектор затянут бурей, в него невозможно попасть.
st14-sector-gate-rear = Улей не может пройти в глубокий тыл: туда нет пути с фронта.
st14-sector-gate-solid = На той стороне сплошная земля: сначала прокопайте проход.
st14-sector-gate-digging = Вы начинаете прокапывать проход в соседний сектор.
st14-sector-side-federation = Федерация
st14-sector-side-arachnid = Улей
st14-sector-capture-start = Сектор { $code }: { $side } держит все ресурсные точки, противник выбит. Если так продержится { $minutes } мин., сектор перейдёт к ним.
st14-sector-capture-stop = Сектор { $code }: захват сорван.
st14-sector-capture-paused = Обе стороны держат сектора друг друга: таймеры захвата остановлены.
st14-sector-captured = Сектор { $code } взят: { $side }.
st14-sector-announcer = Штаб фронта
ent-ST14SectorGateBase = проход в сектор
    .desc = Устаревший маркер: теперь в соседний сектор ведёт любой участок края карты.

## Подсекторы: соту держит тот, чьи постройки стоят на всех её ресурсных точках
st14-nest-no-point = Рядом нет ресурсной точки.
st14-nest-already = На этой точке уже растёт гнездо.
st14-nest-enemy = Точку держит бур людей. Сначала сломай его.
st14-nest-start = Над ресурсной точкой начинает расти гнездо.
st14-nest-done = Гнездо выросло: эта часть сектора за ульем.
ent-ST14HiveNest = гнездо улья
    .desc = Набухший нарост над ресурсной точкой. Пока он стоит, эта часть сектора за ульем.
ent-ST14ActionPlantNest = Вырастить гнездо
    .desc = Вырастить гнездо над ресурсной точкой рядом. Пока оно стоит, эта часть сектора за ульем. Бур людей на точке сначала нужно сломать.

## Припасы фронта
st14-stack-soldier-supplies = солдатские припасы
st14-stack-maintenance-supplies = припасы обслуживания
ent-ST14SoldierSupplies = солдатские припасы
    .desc = Снаряжение, паёк и боезапас на одного бойца. Хранятся в ящике бункерной базы: каждый, кто высаживается на ней, забирает один.
    .suffix = Полные
ent-ST14SoldierSupplies1 = { ent-ST14SoldierSupplies }
    .desc = { ent-ST14SoldierSupplies.desc }
    .suffix = Один
ent-ST14MaintenanceSupplies = припасы обслуживания
    .desc = Брёвна, гвозди, мешки с песком и инструмент. Бункерная база или туннель обслуживания тратят их, чтобы постройки вокруг не разваливались.
    .suffix = Полные
ent-ST14MaintenanceSupplies1 = { ent-ST14MaintenanceSupplies }
    .desc = { ent-ST14MaintenanceSupplies.desc }
    .suffix = Один

## Карта высадки
st14-landing-title = Точка высадки
st14-landing-hint = Выберите, где войти в бой. Высадка на бункерной базе стоит одни солдатские припасы из её ящика.
st14-landing-usual = Обычная высадка
st14-landing-base = Бункерная база в секторе { $code } · припасов: { $supplies }
ent-ST14MaintenanceTunnel = туннель обслуживания
    .desc = Вкопанный в землю склад брёвен, гвоздей и мешков с песком. Положите в него припасы обслуживания, и постройки вокруг не будут разваливаться.
