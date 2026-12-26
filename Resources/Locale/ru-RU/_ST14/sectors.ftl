st14-sector-troopers-won = Десант зачистил сектор: улей уничтожен.
st14-sector-hive-won = Улей удержал сектор: десант уничтожен.

st14-sector-template-command-description = Создаёт пустую карту сектора 350×350 с бурей по краю, высадкой вдоль юго-западной грани и ульем вдоль северо-восточной и сохраняет её в папку данных сервера.
st14-sector-template-command-help = Использование: st14_sector_template [путь] [тайл]. По умолчанию /st14_sector_template.yml и ST14FloorDunes.
st14-sector-template-command-no-tile = Нет тайла { $tile }.
st14-sector-template-command-failed = Не удалось сохранить { $path }.
st14-sector-template-command-done = Шаблон сектора сохранён: { $path }.

st14-sector-generate-command-description = Создаёт готовую местность сектора 350×350: обрывы с входами в пещеры, скалы, ямы, точки ресурсов, трава, камни и следы. Открывает её на новой карте для маппинга.
st14-sector-generate-command-help = Использование: st14_sector_generate <номер карты> [стиль] [сид]. Стили: { $styles }. Без сида местность каждый раз новая.
st14-sector-generate-command-hint-map = номер новой карты, например 500
st14-sector-generate-command-hint-style = стиль местности
st14-sector-generate-command-hint-seed = сид: один и тот же даёт ту же карту
st14-sector-generate-command-taken = Карта { $map } уже есть. Возьмите другой номер или закройте её: rmmap { $map } (несохранённое пропадёт).
st14-sector-generate-command-no-style = Нет стиля { $style }. Есть: { $styles }.
st14-sector-generate-command-no-seed = Сид должен быть целым числом, а не { $seed }.
st14-sector-generate-command-start = Создаю местность, стиль { $style }, сид { $seed }...
st14-sector-generate-command-failed = Местность не получилась: { $error }
st14-sector-generate-command-done = Готово, карта { $map }. Обрывов и холмов: { $bluffs }, гребней: { $ridges }, скал: { $rocks }, ям: { $pits }, входов в пещеры: { $caves }, точек ресурсов: { $points }, декалей: { $decals }.
st14-sector-generate-command-ways = От края до ближайшей точки { $near }–{ $far } тайлов, разница между противоположными сторонами { $uneven }%. До укрытия нигде не дальше { $cover } тайлов.
st14-sector-generate-command-next = Сохранить: savemap { $map } /имя.yml
    Получить эту же местность снова: st14_sector_generate <номер карты> { $style } { $seed }
st14-sector-generate-command-caves = Посмотреть, что за входами в пещеры: st14_sector_caves { $map } { $caves }

st14-sector-caves-command-description = Показывает мапперу пещеры за входами его карты и туннели между ними: строит их на отдельной новой карте. Сама карта не меняется, в раунде пещеры строит сервер.
st14-sector-caves-command-help = Использование: st14_sector_caves <id карты со входами> <id новой карты> [сид].
st14-sector-caves-command-hint-map = карта, на которой стоят входы ST14CaveEntrance
st14-sector-caves-command-hint-new = id новой карты для пещер
st14-sector-caves-command-hint-seed = сид: с тем же сидом пещеры те же
st14-sector-caves-command-no-map = Карты { $map } нет.
st14-sector-caves-command-no-entrances = На карте { $map } нет входов в пещеры. Поставьте ST14CaveEntrance в стену горы вместо двух прямых кусков ST14WallRockFaceFront.
st14-sector-caves-command-done = Пещеры построены на карте { $map }: { $caves }, входов в них: { $entrances }, туннелей: { $tunnels }. К началу боя открыты один или два туннеля, остальные роют жуки. Два входа на расстоянии от 17 до 46 тайлов ведут в одну пещеру.
st14-sector-caves-command-shut = За этими входами пещеры нет, для неё не хватило места: { $entrances }. В раунде они никуда не ведут. Отодвиньте их от других входов и от северной грани.

ent-ST14SpawnPointEngineer = инженер
ent-ST14SectorQueenSlot = место королевы
    .desc = Здесь в начале раунда может появиться королева улья.

st14-sector-gate-closed = Сектор затянут бурей, в него невозможно попасть.
st14-sector-gate-rear = Улей не может пройти в глубокий тыл: туда нет пути с фронта.
st14-sector-gate-solid = На той стороне сплошная земля, прохода нет.
st14-sector-gate-mountains = Здесь горы, прохода нет.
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

## Сторона на войну за регион
st14-side-title = Ваша сторона
st14-side-none = Сторона не выбрана.
    Сменить её до захвата региона будет нельзя.
st14-side-chosen = Вы воюете за { $side }
    до захвата региона.
st14-side-chosen-region = Вы воюете за { $side }
    до захвата региона { $region }.
st14-side-federation = Федерацию
st14-side-arachnids = арахнид
st14-side-pick-federation = За Федерацию
st14-side-pick-arachnids = За арахнид

st14-side-confirm = Точно? { $side }

## Экран выбора стороны

st14-side-choice-title = Выберите сторону
st14-side-choice-play = Как воевать
st14-side-choice-note = Сторона держится до тех пор, пока регион не будет захвачен целиком. Сменить её раньше нельзя.
st14-side-lore-what-title = Что
st14-side-lore-what = Война на уничтожение между Земной Федерацией и Роем арахнид — гигантских жуков, которыми правит воля мозговых жуков.
st14-side-lore-where-title = Где
st14-side-lore-where = Пустынные планеты на окраине обжитого космоса. Каждая разбита на регионы, регион — на сектора с точками ресурсов.
st14-side-lore-when-title = Когда
st14-side-lore-when = Далёкое будущее, разгар войны. Флот высаживает Мобильную пехоту одну волну за другой, Рой выращивает новые ульи быстрее, чем их выжигают.
st14-side-lore-why-title = Почему
st14-side-lore-why = Рой уничтожил колонии Федерации, Федерация пришла уничтожить Рой. Мира не будет: регион достаётся тому, кто удержит все его сектора.
st14-side-federation-name = Федерация
st14-side-federation-motto = Мобильная пехота. Строй, огонь, приказ.
st14-side-federation-lore = Граждане-солдаты Земной Федерации. Их высаживают с орбиты на планеты Роя, чтобы отбить сектор за сектором и удержать их до подхода подкреплений.
st14-side-federation-play = Винтовки, пулемёты и гранаты. Инженеры возводят стены и укрепления на точках ресурсов, медики вытаскивают раненых, командование ставит задачи на карте. Сила — в строю и в огне: держитесь вместе.
st14-side-arachnids-name = Рой
st14-side-arachnids-motto = Арахниды. Когти, яд, число.
st14-side-arachnids-lore = Бесчисленные жуки, которыми правит один разум. Рой роет туннели, выращивает королев и бросает волну за волной на каждого, кто ступил на его землю.
st14-side-arachnids-play = Когти, яд и кислота. Королевы откладывают личинок, мозговой жук ведёт улей, жуки эволюционируют в новых бойцов. Сила — в натиске и числе: рвите строй пехоты и занимайте точки.
