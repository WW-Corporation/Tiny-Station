ent-MobSpaceLeviathan = космический левиафан
    .desc = Когда космос становится слишком тихим, надежды нет, спасения нет, есть только он.

ent-MobSpaceLeviathanSegment = сегмент космического левиафана
    .desc = Массивная часть тела левиафана.

leviathan-mind-rejected = Левиафан никому не подчиняется.

## Объявления

leviathan-awakening-announcement = Что-то огромное пробуждается за пределами света станции.
leviathan-warning-announcement = Дальние сенсоры фиксируют массивный объект, который сужает круги вокруг станции. Прекратите лишний шум, закройте ставни на внешних окнах и не выходите в открытый космос.
leviathan-approaching-announcement = Объект идёт к станции. Тишина. Не бегите, не стреляйте, говорите шёпотом, держитесь подальше от окон и обшивки. Лёгкое оружие его не остановит.
leviathan-leaving-announcement = Объект удаляется от станции.

## Отладочные команды

cmd-whale-no-player = Этой команде нужна ваша позиция: запустите её игроком.
cmd-whale-none = Левиафана нет.
cmd-whale-bad-number = «{ $value }» — не число.

cmd-whalestatus-desc = Показывает стадию левиафана в раунде и чем он занят.
cmd-whalestatus-help = Использование: whalestatus
cmd-whalestatus-stage = Стадия { $stage }, зов { $call } из 500, радиус круга { $ring }, убит в этом раунде: { $killed }.
cmd-whalestatus-visit = Визит: терпения осталось { $patience } с, съедено { $meals } из { $mealsNeeded }, боль { $pain } из { $painLimit }.
cmd-whalestatus-body = { $entity }: позиция { $position }, скорость { $speed }, рывок { $lunging }, урон { $damage }, в желудке { $stomach }.
cmd-whalestatus-behavior = Сам решает: { $auto }. Сценарий { $behavior }, фаза удара { $phase }.
cmd-whalestatus-attention = Внимание: { $target } в точке { $position }, интерес { $interest }, в поле зрения { $visible }.
cmd-whalestatus-place = место
cmd-whalestatus-calm = Ничто не привлекает его внимания.
cmd-whalestatus-retaliation = Ранен: { $target }. Ответит ударом.

cmd-whalewake-desc = Будит левиафана, как это сделала бы провокация: он появляется на дальнем круге, зов начинает расти.
cmd-whalewake-help = Использование: whalewake
cmd-whalewake-done = Левиафан разбужен.
cmd-whalewake-failed = Разбудить не удалось: он уже не спит, убит в этом раунде или на карте нет станции.

cmd-whalecall-desc = Задаёт зов: 150 — набеги на объекты в космосе, 200 — предупреждение, 400 — визит.
cmd-whalecall-help = Использование: whalecall <число от 0 до 500>
cmd-whalecall-done = Зов: { $call }.

cmd-whalevisit-desc = Отправляет левиафана к станции; если он спит, сначала будит.
cmd-whalevisit-help = Использование: whalevisit [now]. С «now» — без объявления и ожидания.
cmd-whalevisit-done = Визит объявлен.
cmd-whalevisit-now = Визит начат.
cmd-whalevisit-failed = Начать визит нельзя на стадии { $stage }.
cmd-whalevisit-hint = без объявления и ожидания

cmd-whaleleave-desc = Заставляет левиафана закончить визит и улететь.
cmd-whaleleave-help = Использование: whaleleave
cmd-whaleleave-done = Левиафан уходит.
cmd-whaleleave-failed = Уходить некому: левиафан спит или уже уходит.

cmd-whalereset-desc = Удаляет всех левиафанов и возвращает всё к началу раунда: спит, цел, не убит.
cmd-whalereset-help = Использование: whalereset
cmd-whalereset-done = Сброшено. Удалено левиафанов: { $count }.

cmd-whalespawn-desc = Создаёт левиафана вне сюжета раунда: он кружит там, где создан, и реагирует на то, что заметит.
cmd-whalespawn-help = Использование: whalespawn [x y]. Без координат — там, где вы стоите.
cmd-whalespawn-done = Левиафан создан в точке { $position }.

cmd-whalestrike-desc = Приказывает удар по точке: разбег, предупреждение, рывок.
cmd-whalestrike-help = Использование: whalestrike [x y]. Без координат — по вашей точке.
cmd-whalestrike-done = Удар по точке { $position }.

cmd-whalenoise-desc = Шумит в точке так, что левиафан слышит откуда угодно. Интерес от 30 — проверит, от 70 — ударит.
cmd-whalenoise-help = Использование: whalenoise [x y] [интерес]. Без координат — в вашей точке, без интереса — 100.
cmd-whalenoise-done = Шум в точке { $position }, интерес { $interest }.

cmd-whalekill-desc = Убивает всех левиафанов уроном, чтобы выпали трофеи.
cmd-whalekill-help = Использование: whalekill
cmd-whalekill-done = Убито левиафанов: { $count }.

cmd-whalegoto-desc = Переносит вас к левиафану.
cmd-whalegoto-help = Использование: whalegoto
cmd-whalegoto-done = Вы у левиафана.

cmd-whalebring-desc = Переносит левиафана к вам целиком, вместе с телом.
cmd-whalebring-help = Использование: whalebring
cmd-whalebring-done = Левиафан перенесён в точку { $position }.

cmd-whalesteer-desc = Ручное управление левиафаном для проверки движения. Выключает его сценарии до «auto».
cmd-whalesteer-help = Использование: whalesteer <go [x y] | orbit [радиус] [x y] | lunge [x y] | speed <тайлов/с> | freeze | auto>
cmd-whalesteer-go = Летит в точку { $position }.
cmd-whalesteer-orbit = Кружит вокруг { $position } на расстоянии { $radius } тайлов.
cmd-whalesteer-lunge = Прицельный рывок через точку { $position }.
cmd-whalesteer-speed = Скорость: { $speed } тайлов в секунду.
cmd-whalesteer-frozen = Заморожен: { $state }.
cmd-whalesteer-auto = Левиафан снова решает сам.
cmd-whalesteer-manual = Ручное управление: сценарии поведения выключены. Вернуть: whalesteer auto.
