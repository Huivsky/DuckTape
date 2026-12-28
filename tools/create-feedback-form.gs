/**
 * Создаёт Google Форму "DuckTape: отзыв тестировщика" и таблицу для ответов.
 *
 * Как запустить:
 * 1. Открой https://script.google.com в аккаунте Google, с которого будешь смотреть ответы.
 * 2. Нажми "Новый проект".
 * 3. Удали код-заглушку и вставь этот файл целиком.
 * 4. Нажми "Запустить". При первом запуске разреши доступ к Google Формам и Таблицам.
 * 5. Открой "Журнал выполнения" (Ctrl+Enter): там будут ссылки на форму, редактирование и таблицу ответов.
 *
 * Скрипт можно запустить повторно: каждый запуск создаёт новую форму и новую таблицу.
 */
function createDuckTapeFeedbackForm() {
  var form = FormApp.create('DuckTape: отзыв тестировщика');
  form.setDescription(
    'Спасибо, что помогаешь проверить DuckTape! Форма займёт 5-7 минут. ' +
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

  // 1. О тебе и установке
  form.addPageBreakItem()
    .setTitle('О тебе и установке')
    .setHelpText('Пара слов о себе и о том, как ставил приложение. Имя и контакт можно не указывать.');

  form.addTextItem()
    .setTitle('Имя или ник')
    .setHelpText('Необязательно. Если разрешишь опубликовать отзыв, он появится с этим ником.');

  form.addTextItem()
    .setTitle('Контакт для связи')
    .setHelpText('Необязательно. Telegram, Discord или e-mail, если готов(а) ответить на уточняющие вопросы.');

  form.addTextItem()
    .setTitle('Версия DuckTape')
    .setHelpText('Версия видна в футере настроек. Например, 0.7.1.')
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Версия Windows')
    .setChoiceValues(['Windows 11', 'Windows 10', 'Другая'])
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Как устанавливал(а) DuckTape')
    .setChoiceValues(['Установщик DuckTape-Setup.exe', 'Scoop', 'Chocolatey', 'Portable-сборка', 'Другое'])
    .showOtherOption(true)
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Какое звуковое устройство использовал(а)')
    .setChoiceValues([
      'Проводная гарнитура 3.5 мм',
      'USB-гарнитура',
      'Bluetooth-гарнитура',
      'Колонки',
      'HDMI или монитор',
      'Несколько устройств',
      'Другое'
    ])
    .showOtherOption(true)
    .setRequired(true);

  form.addScaleItem()
    .setTitle('Насколько легко прошла установка и первый запуск?')
    .setBounds(1, 5)
    .setLabels('Очень сложно', 'Очень легко')
    .setRequired(true);

  // 2. Основной сценарий
  form.addPageBreakItem()
    .setTitle('Основной сценарий')
    .setHelpText('Приглушение музыки, когда в голосовом чате говорят.');

  form.addCheckboxItem()
    .setTitle('Что использовал(а) как источник голоса')
    .setChoiceValues(['Discord', 'Telegram', 'Zoom', 'TeamSpeak', 'Google Meet', 'WhatsApp', 'Другое'])
    .showOtherOption(true)
    .setRequired(true);

  form.addCheckboxItem()
    .setTitle('Что приглушал(а)')
    .setChoiceValues(['Spotify', 'Яндекс Музыка', 'Браузер (YouTube и другое)', 'Игра', 'VLC или другой плеер', 'Другое'])
    .showOtherOption(true)
    .setRequired(true);

  form.addScaleItem()
    .setTitle('Как работает основное приглушение?')
    .setBounds(1, 5)
    .setLabels('Совсем не работает', 'Работает отлично')
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Как быстро музыка становится тише после начала речи?')
    .setChoiceValues(['Слишком медленно', 'Нормально', 'Слишком резко', 'Разницы не заметил(а)'])
    .setRequired(true);

  form.addScaleItem()
    .setTitle('Насколько плавно возвращается громкость после разговора?')
    .setBounds(1, 5)
    .setLabels('Резкий скачок', 'Очень плавно')
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Были ли случаи, когда громкость не вернулась или осталась тихой?')
    .setChoiceValues([
      'Нет, громкость всегда возвращалась',
      'Да, после разговора',
      'Да, после выхода из DuckTape',
      'Да, после обновления',
      'Да, в другой ситуации'
    ])
    .setRequired(true);

  form.addParagraphTextItem()
    .setTitle('Если громкость зависла: что ты делал(а) и как это исправил(а)?')
    .setHelpText('Необязательно. Пригодится любое описание: приложения, устройства, примерное время.');

  form.addMultipleChoiceItem()
    .setTitle('Работает ли приглушение сразу для нескольких целей?')
    .setChoiceValues(['Да, проверил(а) 2-3 приложения', 'Да, но уровни путаются', 'Нет, не проверял(а)'])
    .setRequired(true);

  // 3. Микрофон, профили и управление
  form.addPageBreakItem()
    .setTitle('Микрофон, профили и управление')
    .setHelpText('Если что-то из этого не проверял(а), так и выбери.');

  form.addMultipleChoiceItem()
    .setTitle('Микрофонный режим')
    .setChoiceValues(['Работает', 'Работает с проблемами', 'Не проверял(а)'])
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Профили и горячие клавиши')
    .setChoiceValues(['Работают', 'Работают с проблемами', 'Не проверял(а)'])
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Переключение устройств вывода или микрофона во время разговора')
    .setChoiceValues(['Всё ок', 'Были проблемы', 'Не проверял(а)'])
    .setRequired(true);

  form.addScaleItem()
    .setTitle('Насколько понятны настройки без подсказок?')
    .setBounds(1, 5)
    .setLabels('Совсем непонятно', 'Всё очевидно')
    .setRequired(true);

  form.addParagraphTextItem()
    .setTitle('Что было непонятно в интерфейсе или обучении?')
    .setHelpText('Необязательно. Можно назвать конкретный экран или шаг.');

  // 4. Впечатление
  form.addPageBreakItem()
    .setTitle('Впечатление')
    .setHelpText('Самое важное: как тебе приложение в целом.');

  form.addScaleItem()
    .setTitle('Оцени интерфейс DuckTape')
    .setBounds(1, 5)
    .setLabels('Ужасно', 'Отлично')
    .setRequired(true);

  form.addScaleItem()
    .setTitle('Насколько DuckTape решает твою задачу?')
    .setBounds(1, 5)
    .setLabels('Совсем не решает', 'Полностью решает')
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Будешь ли пользоваться DuckTape дальше?')
    .setChoiceValues(['Да, постоянно', 'Да, иногда', 'Пока не уверен(а)', 'Нет'])
    .setRequired(true);

  form.addMultipleChoiceItem()
    .setTitle('Порекомендуешь DuckTape другу?')
    .setChoiceValues(['Точно да', 'Скорее да', 'Скорее нет', 'Точно нет'])
    .setRequired(true);

  form.addParagraphTextItem()
    .setTitle('Что понравилось больше всего?')
    .setHelpText('Необязательно.');

  form.addParagraphTextItem()
    .setTitle('Что бесит или чего не хватает?')
    .setHelpText('Необязательно. Это самое ценное для следующих версий.');

  form.addParagraphTextItem()
    .setTitle('Что ещё хочешь передать разработчику?')
    .setHelpText('Необязательно.');

  // 5. Публикация отзыва
  form.addPageBreakItem()
    .setTitle('Публикация отзыва')
    .setHelpText('Нужно только для того, чтобы делиться отзывами на странице проекта.');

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
