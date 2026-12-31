st14-hive-ui-title = Эволюция улья
st14-hive-ui-points = Очки эволюции: {$evolution}    Оч. улья: {$hive}
st14-hive-ui-biomass = Биомасса: {$biomass}/{$needed}
st14-hive-ui-tab-hive = Прокачка улья
st14-hive-ui-tab-closed = Мозговой жук ещё не открыл этот тир ({$cost} оч. улья).
st14-hive-ui-tab-closed-tooltip = Закрыто: открывает мозговой жук за очки улья
st14-hive-ui-tier = Тир {$tier} · цена {$cost}
st14-hive-ui-from = Из: {$castes}
st14-hive-ui-evolve = Эволюционировать
st14-hive-ui-hatch = Вырасти
st14-hive-ui-status-current = Это ты
st14-hive-ui-status-points = Мало очков
st14-hive-ui-status-biomass = Мало биомассы
st14-hive-ui-status-tab = Тир закрыт
st14-hive-ui-status-species = Вид закрыт
st14-hive-ui-status-unreachable = Не из твоей касты
st14-hive-ui-hive-points = Очки улья: {$points}
st14-hive-ui-hive-brain = Ты мозг улья. Трать очки на новые тиры и виды.
st14-hive-ui-hive-not-brain = Куда идёт эволюция улья, решает только мозговой жук.
st14-hive-ui-hive-tabs = Тиры
st14-hive-ui-hive-tab = Тир {$tab}
st14-hive-ui-hive-species = Виды
st14-hive-ui-hive-open = открыт
st14-hive-ui-hive-buy = Открыть за {$cost}
st14-hive-ui-tab-empty = В этом тире пока нет каст.
st14-hive-ui-hive-tab-empty = (пока нет каст)

st14-hive-not-enough-hive-points = У улья не хватает очков.
st14-hive-evolved = В улье новый жук: {$caste}!
st14-hive-eat-not-food = Это нельзя съесть.
st14-hive-eat-alive = Оно ещё живое.
st14-hive-eat-full = Ты сыт. Выбери, во что вырасти!
st14-hive-larva-fed = Ты личинка и просыпаешься в пещере рядом с королевой. Она тебя уже накормила: открой меню эволюции и вырасти в воина.
st14-hive-eat-larva = Биомасса {$biomass}/{$needed}
st14-hive-corpse-eaten = От тела остались одни кости.

st14-brain-suck-start = Мозговой жук пробивает череп: {$target}!
st14-brain-suck-not-trooper = Тут нет мозга, который стоит высасывать.
st14-brain-suck-dead = Этот мозг уже мёртв.
st14-brain-suck-done = Мозговой жук высасывает мозг: {$target}.
st14-brain-suck-hive = Улей насыщается: +{$points} оч. улья
st14-brain-suck-hive-command = Мозг командира! +{$points} оч. улья

st14-ghost-role-larva-name = Личинка жука
st14-ghost-role-larva-description = Свежая личинка улья. Поедай трупы десантников, и вырасти в воина улья.
st14-ghost-role-larva-rules = Ты жук улья. Слушайся мозгового жука, защищай королев и уничтожай десантников.

st14-caste-larva = Личинка
st14-caste-brain-bug = Мозговой жук
st14-caste-warrior = Жук-воин
st14-caste-warrior-desc = Обычный солдат улья.
st14-caste-tiger = Жук-тигр
st14-caste-tiger-desc = Полосатый убийца в тяжёлой броне.
st14-caste-spitter = Жук-плевун
st14-caste-spitter-desc = Плюётся кислотой, перекидывает её через стены и выдыхает её струёй.
st14-caste-shard = Жук-осколок
st14-caste-shard-desc = Стреляет осколками со спины и поднимает шипы из земли.

st14-job-name-brain-bug = Мозговой жук
st14-job-description-brain-bug = Разум улья. Высасывай мозги живых десантников, которых притаскивают жуки, и решай, какие тиры и виды открывает улей.
st14-job-supervisors-brain-bug = никому, ты и есть улей
st14-department-hive = Улей
st14-department-hive-description = Жуки Клендату.

ent-ST14MobBugLarva = личинка жука
    .desc = Бледная личинка улья, голодная до мертвечины.
ent-ST14MobBugLarvaFed = { ent-ST14MobBugLarva }
    .desc = { ent-ST14MobBugLarva.desc }
ent-ST14MobBrainBug = мозговой жук
    .desc = Раздутая пульсирующая туша с длинным хоботком. Им думает улей.
ent-ST14MobBugQueen = королева улья
    .desc = Сердце улья, раздутое от яиц. Убейте её, и улей уже не вырастет.
ent-ST14SpawnPointBrainBug = мозговой жук
ent-ST14MobBugWarrior = жук-воин
    .desc = Обычный солдат улья: четыре ноги, пара клешней и никакого страха.
ent-ST14MobBugTiger = жук-тигр
    .desc = Полосатый убийца в тяжёлых пластинах, страшно острый.
ent-ST14MobBugSpitter = жук-плевун
    .desc = Железы между пластинами раздуты от кислоты. Подходить ближе ему незачем.
ent-ST14MobBugShard = жук-осколок
    .desc = На спине торчат осколки застывшей плазмы. Где один улетел, растёт новый.

ent-ST14ActionHiveEvolve = Эволюция
    .desc = Открыть меню эволюции улья.
ent-ST14ActionEatCorpse = Съесть труп
    .desc = Вырвать биомассу из трупа, чтобы вырасти в первую касту.
ent-ST14ActionBrainSuck = Высосать мозг
    .desc = Пробить череп живого десантника и высосать мозг. Улей получает очки, десантник погибает навсегда.
st14-chat-radio-hive = Улей

st14-emote-name-bug-screech = Визг
st14-emote-name-bug-roar = Рёв
st14-emote-name-bug-taunt = Шипение
st14-emote-name-bug-alarm = Стрекот
st14-emote-msg-bug-screech = визжит
st14-emote-msg-bug-roar = ревёт
st14-emote-msg-bug-taunt = шипит
st14-emote-msg-bug-alarm = стрекочет

st14-ui-options-bug-footsteps-volume = Шаги жуков:

st14-job-name-bug = Жук
st14-job-description-bug = Ты просыпаешься личинкой в пещере рядом с королевой. Она тебя уже накормила: открой меню эволюции и вырасти в воина. Охоться на десантников и тащи живых к мозговому жуку.
st14-job-supervisors-bug = мозговому жуку
ent-ST14SpawnPointBug = жук
ent-ST14BugWarriorPreview = жук-воин
ent-ST14BrainBugPreview = мозговой жук

st14-alerts-bug-health-name = Панцирь
st14-alerts-bug-health-desc = Сколько твоего тела ещё цело. Зелёный: здоров, красный: на грани смерти.
st14-alerts-bug-dead-name = Мёртв
st14-alerts-bug-dead-desc = Улей продолжит жить без тебя.


st14-bug-grab-invalid = Схватить можно только живого десантника.
st14-bug-grab-in-barricade = Ты сцеплен в стене и не можешь схватить.
st14-bug-grab-victim = Вас схватили клешни! Жмите показанные кнопки, чтобы вырваться!
st14-bug-grab-start = Жук хватает {$target} клешнями!
st14-bug-grab-miss = Добыча увернулась.
st14-bug-grab-perfect = Идеально!
st14-bug-grab-ui-title = ВЫРЫВАЙСЯ!
st14-bug-grab-ui-hint = Жми кнопку, когда кольцо сомкнётся
st14-bug-grab-broke-free = {$target} вырывается из клешней!
st14-bug-grab-shot-off = Клешни разжимаются, {$target} падает на землю!
st14-bug-grab-let-go = Жук отпускает {$target}.
st14-bug-barricade-busy = Сначала отпусти добычу.
st14-bug-barricade-formed = Воины сцепляются в живую стену!
st14-bug-barricade-joined = Ты в стене из {$count} тел. Пули разобьются о панцири.
st14-bug-execute-invalid = Казнить можно только живого десантника.
st14-bug-execute-miss = Добыча ускользнула.
st14-bug-execute-healthy = {$target} ещё крепок. Казнить можно только тех, у кого меньше {$percent}% здоровья.
st14-bug-leap-too-far = Слишком далеко для прыжка.
st14-bug-execute-kill = Тигр казнит {$target}!
st14-bug-last-rush = Тигр отказывается умирать и впадает в ярость!

ent-ST14ActionBugGrab = Хватка в улей
    .desc = Кликни рядом с десантником в любом месте экрана, чтобы прыгнуть на него, сбить с ног и унести в клешнях к мозговому жуку, тот сразу начнёт сосать мозг. Пули по добыче попадают в тебя. Нажми ещё раз, чтобы бросить. Тратит 60 стамины.
ent-ST14ActionBugBarricade = Живая баррикада
    .desc = Сцепиться телами с тремя воинами рядом в стену. Пули разбиваются о неё, раны делятся на всех, но никто в стене не ходит. Нажми ещё раз, чтобы рассыпаться.
ent-ST14ActionBugExecute = Казнь
    .desc = Кликни рядом с тяжело раненым десантником в любом месте экрана, чтобы прыгнуть на него. Он умирает на месте и лечит тебя. На здоровых тигр не прыгает. Тратит 30 стамины.

st14-larva-ride-invalid = Здесь нет жука, на которого можно запрыгнуть.
st14-larva-ride-taken = На этом жуке уже сидит личинка.
st14-larva-ride-mounted = Ты на спине: {$mount}.
st14-larva-ride-carrying = На спину запрыгнула личинка.
st14-larva-ride-fell = Личинка падает со спины!
st14-brain-scream = Мозговой жук издаёт пронзительный вопль!
st14-brain-scream-victim = В ушах звенит, перед глазами всё плывёт!

ent-ST14ActionLarvaRide = Оседлать жука
    .desc = Запрыгнуть на спину жуку рядом. Там тебя не ранят, а если жук погибнет, ты упадёшь. Нажми ещё раз, чтобы спрыгнуть.
ent-ST14ActionBrainScream = Вопль улья
    .desc = Долгий пронзительный крик: 15 секунд у десантников вокруг всё плывёт, двоится и мерцает перед глазами, а в ушах стоит звон. Тратит 60 нейро.
ent-ST14ActionBrainStupor = Мозговой ступор
    .desc = Кликни рядом с десантником в любом месте экрана, чтобы залезть ему в голову. 12 секунд он видит самые жуткие видения, ничего не слышит и не может пошевелиться. Тратит 40 нейро.
st14-brain-stupor-invalid = Здесь нет разума, в который можно залезть.
st14-brain-stupor-far = Этот разум слишком далеко.
st14-brain-stupor-done = Ты в голове у {$target}.
st14-brain-stupor-victim = Что-то лезет в твою голову! Ты не можешь пошевелиться!
st14-brain-stupor-free = Видения отпускают, тело снова слушается.
st14-larva-thrown = Тебя швырнули вперёд!
ent-ST14ActionThrowLarva = Швырнуть личинку
    .desc = Сбросить личинку со спины и швырнуть туда, куда кликнешь, до 5 клеток.

## Callsigns of player bugs, the number of the character follows
st14-caste-larva-callsign = Личинка
st14-caste-brain-bug-callsign = Мозг
st14-caste-warrior-callsign = Воин
st14-caste-tiger-callsign = Тигр
st14-caste-spitter-callsign = Плевун
st14-caste-shard-callsign = Осколок

# Запасы и броня жука: полоски внизу экрана и подсказка, когда на способность не хватает
st14-bug-bar = { $name } { $amount } / { $max }
st14-bug-bar-stamina = Стамина
st14-bug-bar-acid = Кислота
st14-bug-bar-neuro = Нейро
st14-bug-bar-shards = Осколки
st14-bug-bar-armor = Броня
st14-bug-reserve-lack = { $kind ->
    [acid] Мало кислоты: нужно { $price }, есть { $amount }.
    [neuro] Мало нейро: нужно { $price }, есть { $amount }.
    [shards] Мало осколков: нужно { $price }, есть { $amount }.
   *[stamina] Мало стамины: нужно { $price }, есть { $amount }.
}

# Плевун и осколок
st14-bug-arc-rock = Туда не закинуть: мешает скала.
st14-bug-lob-walking = Сначала остановись.
st14-bug-lob-broken = Ты сдвинулся, сгусток пропал.
st14-bug-lob-hit = Кислота льётся прямо на тебя!
st14-bug-acid-in = Кислота жжёт ноги, выбирайся!
st14-bug-acid-venom = Яд из кислоты проникает в кровь!
st14-bug-breath-in = Кислота жжёт кожу, уходи из-под струи!
st14-bug-spikes-hit = Шипы из земли сбивают тебя с ног!
st14-bug-spikes-blocked = Здесь шипам не выйти из земли.
st14-bug-spikes-hint-bend = Зажми ПКМ и веди мышь, чтобы согнуть путь
st14-bug-spikes-hint-strike = ЛКМ: ударить · щелчок ПКМ: отмена

ent-ST14ActionAcidLob = Плевок по дуге
    .desc = Стой на месте и выбери точку до 12 клеток от себя. За три секунды ты набираешь сгусток кислоты и бросаешь его высоко, через любую стену. Он обжигает того, на кого упал, и оставляет лужу, в ней плавятся стены и пилоны инженеров. Сдвинешься, и всё сорвётся. Под землёй сквозь скалу не закинуть. Тратит 75 кислоты.
ent-ST14ActionCrushSpit = Дробящий плевок
    .desc = Тяжёлый плевок в одного десантника. Весь удар достаётся ему, а тем, кто стоит вплотную, до четырёх человек, по половине. Рядом со стеной или пилоном ранит только одного. Тратит 50 кислоты.
ent-ST14ActionAcidBreath = Кислотное дыхание
    .desc = Выбери сторону и выдыхай струю кислоты, до 5 клеток, 5 секунд. Ходить при этом можно, но в полтора раза медленнее, а струя поворачивается за курсором. Кто в неё попал, получает ожоги, а токсины с кожи вредят ему и потом. Стены и скалы её не пропускают. Тратит 50 кислоты.
ent-ST14ActionBugSpit = Плевок
    .desc = Пока включено, держи левую кнопку мыши, чтобы плеваться кислотой в сторону курсора, раз в секунду. Нажми ещё раз, чтобы перестать. Кнопка боя включает когти. Тратит 5 кислоты за плевок.
ent-ST14ActionBugShard = Выстрел осколком
    .desc = Пока включено, держи левую кнопку мыши, чтобы стрелять осколками в сторону курсора, раз в секунду. Нажми ещё раз, чтобы перестать. Кнопка боя включает когти. Тратит 2 осколка за выстрел.
ent-ST14ActionShardRain = Дождь осколков
    .desc = Выбери место до 15 клеток от себя. Три залпа осколков летят высоко, через любую стену, и падают вокруг него. Под землёй сквозь скалу не закинуть. Тратит 80 осколков.
ent-ST14ActionShardBurst = Разброс
    .desc = Две с половиной секунды осколки летят с твоей спины во все стороны на три клетки. Ходить при этом можно. Тратит 50 осколков.
ent-ST14ActionGroundSpikes = Шипы из земли
    .desc = Ударь по земле, и шипы побегут от тебя на 10 клеток, ранят всех на пути и собьют с ног. Сторону выбирай курсором. Зажми правую кнопку мыши и веди мышь влево или вправо, чтобы заранее согнуть их путь, потом ударь левой. Короткий щелчок правой отменяет. Стены, скалы и ямы останавливают шипы. Тратит 50 осколков.
ent-ST14AcidPool = лужа кислоты
    .desc = Шипит и разъедает всё, до чего дотянется. Чем дольше в ней стоишь, тем больнее.

# Туннели между пещерами
st14-tunnel-not-here = Копать можно только под землёй, в пещерах.
st14-tunnel-start = Упрись в скалу и ползи. Ближайшая пещера без туннеля { $way }, { $distance } м.
st14-tunnel-start-all = Упрись в скалу и ползи. Все пещеры уже соединены.
st14-tunnel-hard = Эту породу не прокопать, обойди её.
st14-tunnel-edge = Дальше сплошная скала, здесь сектор кончается.
st14-tunnel-hive-message = [color={ $color }]\[{ $channel }\] { $message }[/color]
st14-tunnel-hive-digs = Рабочие жуки роют туннель от { $from } пещеры к { $to }.
st14-tunnel-joined = Туннель пробит: { $first } и { $second } пещеры теперь соединены.
st14-tunnel-joined-same = Туннель пробит: ещё две пещеры улья соединены.
st14-tunnel-way-0 = на востоке
st14-tunnel-way-1 = на северо-востоке
st14-tunnel-way-2 = на севере
st14-tunnel-way-3 = на северо-западе
st14-tunnel-way-4 = на западе
st14-tunnel-way-5 = на юго-западе
st14-tunnel-way-6 = на юге
st14-tunnel-way-7 = на юго-востоке
st14-tunnel-cave-0 = восточная
st14-tunnel-cave-1 = северо-восточная
st14-tunnel-cave-2 = северная
st14-tunnel-cave-3 = северо-западная
st14-tunnel-cave-4 = западная
st14-tunnel-cave-5 = юго-западная
st14-tunnel-cave-6 = южная
st14-tunnel-cave-7 = юго-восточная
st14-tunnel-cave-of-0 = восточной
st14-tunnel-cave-of-1 = северо-восточной
st14-tunnel-cave-of-2 = северной
st14-tunnel-cave-of-3 = северо-западной
st14-tunnel-cave-of-4 = западной
st14-tunnel-cave-of-5 = юго-западной
st14-tunnel-cave-of-6 = южной
st14-tunnel-cave-of-7 = юго-восточной

ent-ST14ActionBugDig = Рыть туннель
    .desc = Только под землёй, в пещерах. Включи, упрись в скалу и ползи: ты прокопаешь ход, куда захочешь. Нажми ещё раз, чтобы перестать.
ent-ST14MobBugWorker = рабочий жук
    .desc = Роет туннели улья и больше ни о чём не думает. Кусает тех, кто подойдёт слишком близко.
