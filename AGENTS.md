# Инструкции Locations

Действуют корневые правила Clayzor, FORM-01–09, DR-01, данные и ClayGrid. Спецификация переноса — `promts/Locations/00_README.md`.

- Development URL — `http://localhost:5021`; не занимать порт другим приложением и не оставлять параллельные экземпляры Locations.
- Основная БД — `DS_user`/`Инвентаризация`; схема и SQL-объекты не изменяются.
- Дерево Search сначала повторяет `TerritorialEntitySearch`, затем добавляет свойства legacy Locations.
- Главное меню — только общий `ClayInventoryMainMenu` из отдельной сборки `Clayzor.Lib.Web.Menu.Queries`; справка вычисляется по текущему URL. Не создавать прикладную копию меню или обёртку.
- Общие стили Inventory/Locations находятся в RCL. В `wwwroot/css/app.css` допустима только специфика Locations.
- Прикладной Web-проект не содержит SQL, Repository и CRUD-прокси. Модели, чтение и запись — в `Clayzor.Lib.Entities/Locations`.
- Таблицы — `ClayGrid`, дерево — `ClayTreeView`, карточки — `ClayEntityForm`, окна — `ClayFormWindowService`.
- До реализации записывающих L03/L04 не изображать успешное добавление, изменение или удаление.
