/**
 * Создаёт Google Форму «DuckTape: отзыв тестировщика» и таблицу для ответов.
 *
 * Как запустить:
 * 1. Открой https://script.google.com в аккаунте Google, с которого будешь смотреть ответы.
 * 2. Нажми «Новый проект».
 * 3. Удали код-заглушку и вставь этот файл целиком.
 * 4. Нажми «Запустить». При первом запуске разреши доступ к Google Формам и Таблицам.
 * 5. Открой «Журнал выполнения» (Ctrl+Enter): там будут ссылки на форму, редактирование и таблицу ответов.
 *
 * Скрипт можно запустить повторно: каждый запуск создаёт новую форму и новую таблицу.
 */
function createDuckTapeFeedbackForm() {
  var form = FormApp.create('DuckTape: отзыв тестировщика');
  form.setDescription(
    'Спасибо, что помогаешь проверить DuckTape! Форма займёт около минуты. ' +
    'Отвечай на русском или английском, как удобно.\n\n' +
    'Форма нужна для общего отзыва о приложении и впечатлений от тестирования. ' +
    'Если нашёл баг, лучше создай issue по шаблону: https://github.com/Huivsky/DuckTape/issues/new/choose\n\n' +
    'Не присылай пароли, токены и личные данные. Логи и скриншоты перед отправкой очисти ' +
    'от имён пользователей, локальных путей и названий приватных серверов.'
  );
  form.setProgressBar(true);
  form.setCollectEmail(false);
  form.setLimitOneResponsePerUser(false);
  form.setAllowResponseEdits(true);
  form.setConfirmationMessage(
    'Спасибо! Если нашёл баг, продублируй его, пожалуйста, issue на GitHub: ' +
    'https://github.com/Huivsky/DuckTape/issues/new/choose'
  );

  // 1. Имя или ник и контакт для связи
  form.addTextItem()
    .setTitle('Имя или ник и контакт для связи')
    .setHelpText('Необязательно. Контакт нужен, только если готов(а) ответить на уточняющие вопросы.')
    .setRequired(false);

  // 2. Версия DuckTape
  form.addTextItem()
    .setTitle('Версия DuckTape')
    .setHelpText('Например, 0.7.1. Версия видна в футере настроек.')
    .setRequired(true);

  // 3. Версия Windows
  form.addMultipleChoiceItem()
    .setTitle('Версия Windows')
    .setChoiceValues(['Windows 11', 'Windows 10', 'Другая'])
    .setRequired(true);

  // 4. Способ установки
  form.addMultipleChoiceItem()
    .setTitle('Как устанавливал(а) DuckTape')
    .setChoiceValues(['Установщик DuckTape-Setup.exe', 'Scoop', 'Chocolatey', 'Portable-сборка', 'Другое'])
    .setRequired(true);

  // 5. Основное приглушение
  form.addScaleItem()
    .setTitle('Как работает основное приглушение?')
    .setBounds(1, 5)
    .setLabels('Совсем не работает', 'Работает отлично')
    .setRequired(true);

  // 6. Что сломалось
  form.addParagraphTextItem()
    .setTitle('Что сломалось или было странно?')
    .setHelpText('Опиши, что делал(а), что ожидал(а) и что произошло. Особенно если громкость зависла или не вернулась.')
    .setRequired(false);

  // 7. Впечатления и пожелания
  form.addParagraphTextItem()
    .setTitle('Что понравилось, что бесит и чего не хватает?')
    .setRequired(false);

  // 8. Готовность пользоваться дальше
  form.addMultipleChoiceItem()
    .setTitle('Будешь ли пользоваться DuckTape дальше?')
    .setChoiceValues(['Да, постоянно', 'Да, иногда', 'Пока не уверен(а)', 'Нет'])
    .setRequired(true);

  // 9. Публикация отзыва
  form.addMultipleChoiceItem()
    .setTitle('Можно ли опубликовать твой отзыв на странице DuckTape или в соцсетях?')
    .setChoiceValues(['Да, можно с ником', 'Да, но анонимно', 'Нет, только для разработчика'])
    .setRequired(true);

  var sheet = SpreadsheetApp.create('DuckTape: ответы тестировщиков');
  form.setDestination(FormApp.DestinationType.SPREADSHEET, sheet.getId());

  Logger.log('Форма: ' + form.getPublishedUrl());
  Logger.log('Редактирование: ' + form.getEditUrl());
  Logger.log('Таблица ответов: ' + sheet.getUrl());
  return form.getPublishedUrl();
}
