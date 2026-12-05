# FruitTally · Akbusat_AI

FruitTally — настольное приложение для быстрого подсчёта фруктов по фотографии. Оно выделяет отдельные яблоки, бананы, груши и апельсины, сохраняет результаты в локальную историю и экспортирует их в JSON. Проект команды Akbusat_AI для AtomAI Hack.

## Запуск на Windows 10/11 x64

1. Установите Python x64 и создайте окружение: `py -m venv training\.venv`.
2. Установите зависимости: `training\.venv\Scripts\python.exe -m pip install ultralytics==8.3.200`.
3. Поместите проверенный файл `best.pt` рядом с `Start.cmd`. SHA-256 весов и параметры детектора указаны в [settings.json](settings.json). Ссылка на веса и авторские фото добавляется при публикации артефактов.
4. Запустите `Start.cmd`, нажмите **Открыть фото** и выберите JPEG или PNG. Кнопки **Сохранить результат** и **Экспорт JSON** доступны в окне приложения.

Для запуска с проверенными весами Ollama не требуется. История хранится в `%LOCALAPPDATA%\FruitTally`.

## Калорийность

Для каждого объекта приложение показывает примерную калорийность на основе типовой съедобной порции. При вводе массы съедобной части для класса итог пересчитывается по формуле «граммы × ккал на 100 г ÷ 100». Для яблок, бананов, груш и апельсинов используются соответственно 52, 89, 57 и 47 ккал на 100 г. [USDA FoodData Central](https://fdc.nal.usda.gov/)

## Проверка модели

На 50 собственных проверочных фото зафиксированная версия получила mAP50 **96,86%**, mAP50–95 **69,30%**, macro F1 **93,73%**, среднюю MAE подсчёта по четырём классам **0,045**. На 42 из 50 снимков все четыре счётчика совпали с разметкой. По классам и настройкам см. [metrics.json](training/metrics.json) и [инструкцию по оценке](training/EVALUATION.md).

## Источники данных

- Авторские фото и разметка Akbusat_AI.
- Fruit Freshness Detection Dataset, Apache-2.0. [GitHub](https://github.com/zijianchen98/Fruit-freshness-detection-dataset)
- Fruit, версия 1, CC BY 4.0. [Roboflow](https://universe.roboflow.com/zyhwp/fruit-c4mlc/dataset/1)
- Pear fruit, версия 1, CC BY 4.0. [Roboflow](https://universe.roboflow.com/beetroot/pear-fruit/dataset/1)
- Fruit Images for Object Detection. [Kaggle](https://www.kaggle.com/datasets/mbkinaci/fruit-images-for-object-detection)

