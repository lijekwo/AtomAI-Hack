# FruitTally · Akbusat_AI

FruitTally — приложение для Windows, которое считает яблоки, бананы, груши и апельсины по фотографии. Оно показывает рамку вокруг каждого найденного плода, количество по видам и примерную калорийность. Сценарий для небольшой торговой точки — сфотографировать выкладку, сохранить результат и при необходимости выгрузить его в JSON.

![FruitTally на Windows: пять найденных плодов, рамки, счётчики и калорийность](docs/%D0%A1%D0%BD%D0%B8%D0%BC%D0%BE%D0%BA%20%D1%8D%D0%BA%D1%80%D0%B0%D0%BD%D0%B0%202026-12-05%20150429.png)

На примере найдены два яблока, банан, груша и апельсин. Калорийность показана по типовым порциям.

## Файлы для жюри

Авторский датасет Akbusat_AI содержит 230 фото и проверенную разметку. [Папка проекта на Google Диске](https://drive.google.com/drive/folders/1iOylNsjUkyKrQrLLWkQO8RdMqQFttXqn?usp=sharing)

Для запуска нужен архив `FruitTally-Windows-Submission.zip` с приложением и весами. Для воспроизведения метрик нужен `FruitTally-validation.zip` с подготовленной проверочной выборкой.

## Запуск на Windows 10/11 x64

1. Скачайте и полностью распакуйте `FruitTally-Windows-Submission.zip`. В архиве лежат `FruitTally.exe`, проверенные веса `best.pt` и настройки модели. Перейдите в папку проекта по ссылке выше.
2. Установите [Python 3.11 для Windows x64](https://www.python.org/downloads/windows/). Откройте PowerShell в распакованной папке и выполните команды ниже.
3. Запустите `FruitTally.exe`. Если вы работаете из исходников, положите `best.pt` из архива в корень репозитория и запустите `Start.cmd`.

```powershell
py -3.11 -m venv training\.venv
.\training\.venv\Scripts\python.exe -m pip install ultralytics==8.3.200
```

С этой конфигурацией анализ выполняется локально. Подходит CPU. Ollama для этой версии не требуется.

## Проверка приложения за минуту

1. Нажмите **Открыть фото** и выберите JPEG или PNG. Для первого кадра подойдут несколько целых плодов на столе.
2. Проверьте рамки и счётчики в разделе **Найденные фрукты**. Номер на рамке соответствует номеру в списке.
3. Для уточнения калорий введите **общую массу съедобной части** в граммах по выбранному виду. Например, для 160 г яблока итог составит 83,2 ккал. Масса с кожурой банана или апельсина в это поле не подходит.
4. Нажмите **Сохранить результат**. Выберите запись в истории, чтобы открыть её или выгрузить через **Экспорт JSON**. История и сохранённые снимки хранятся в `%LOCALAPPDATA%\FruitTally`.

Без введённого веса приложение рассчитывает калории по типовой порции. Если вес введён, оно распределяет его между плодами одного вида по относительному размеру рамок. Сильное перекрытие и разная дистанция до камеры снижают точность распределения. Для расчёта используются 52, 89, 57 и 47 ккал на 100 г яблок, бананов, груш и апельсинов соответственно. [USDA FoodData Central](https://fdc.nal.usda.gov/)

## Качество детекции и подсчёта

Результаты на 50 авторских проверочных фото, включая 10 кадров без целевых фруктов. На **42 из 50** снимков совпали все четыре счётчика.

| Класс | Precision | Recall | F1 | MAE подсчёта |
|---|---:|---:|---:|---:|
| Яблоко | 92,59% | 100% | 96,15% | 0,04 |
| Банан | 87,50% | 82,35% | 84,85% | 0,08 |
| Груша | 92,59% | 100% | 96,15% | 0,04 |
| Апельсин | 95,65% | 100% | 97,78% | 0,02 |

**mAP50 — 96,86% · mAP50–95 — 69,30% · macro F1 — 93,73% · средняя MAE по четырём классам — 0,045 фрукта на фото и класс.** MAE показывает ошибку количества, а mAP характеризует ещё и точность рамок. На плотной выкладке и в связках с сильным перекрытием возможен недосчёт. [Полные метрики](training/metrics.json)

## Воспроизведение оценки

Разместите `best.pt` в корне репозитория. Распакуйте `FruitTally-validation.zip` в папку `reference-val`, чтобы в ней появились `images/val` и `labels/val`. Это те же 50 подготовленных кадров, на которых получена таблица выше.

```powershell
.\training\.venv\Scripts\python.exe training/evaluate.py validate --dataset reference-val --weights best.pt --imgsz 960 --nms-iou 0.40 --max-det 300 --confidence 0.35 --device cpu --out own-results
```

Для фото организаторов укажите папку с изображениями. Команда использует те же параметры и проверяет хеш весов.

```powershell
.\training\.venv\Scripts\python.exe training/evaluate.py predict --images organizers-photos --weights best.pt --lock settings.json --device cpu --out organizers-results
```

Результаты появятся в `predictions.json`. Параметры и SHA-256 весов зафиксированы в [settings.json](settings.json). Результаты на наборе организаторов добавляются отдельным прогоном.

## Источники данных

- **Авторские данные Akbusat_AI.** Архив `FruitTally-own-dataset.zip` содержит 230 оригинальных фото, из них 180 в `train` и 50 в `val`, и файл ручной проверки разметки `annotations.json`. [Авторский датасет на Google Диске](https://drive.google.com/drive/folders/1iOylNsjUkyKrQrLLWkQO8RdMqQFttXqn?usp=sharing)
- **Fruit Freshness Detection Dataset**, Apache-2.0. Снимки фруктов разной спелости и состояния. [GitHub](https://github.com/zijianchen98/Fruit-freshness-detection-dataset)
- **Fruit v1 и Pear fruit v1**, CC BY 4.0. Внешние размеченные примеры. [Fruit](https://universe.roboflow.com/zyhwp/fruit-c4mlc/dataset/1) · [Pear fruit](https://universe.roboflow.com/beetroot/pear-fruit/dataset/1)
- **Fruit Images for Object Detection.** Из архива добавлено 95 тренировочных фото. [Kaggle](https://www.kaggle.com/datasets/mbkinaci/fruit-images-for-object-detection)

