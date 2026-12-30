# Зависимости и лицензии
Собственные C#-исходники и тесты ChatVoice Studio, сценарии сборки и документация — MIT (корневой LICENSE). Сторонние материалы не перелицензируются:
- [Supertonic 3](https://huggingface.co/Supertone/supertonic-3), Supertone Inc., лицензия OpenRAIL-M для модели и профилей, ограничения §5 и Attachment A включены в `licenses/SUPERTONIC-OpenRAIL-M.txt` и `licenses/TERMS-SUPERTONIC-RU.md`. Голос синтетический; указать зрителям. INT8 преобразование выполнено upstream sherpa-onnx, ChatVoice не заявляет об одобрении Supertone. Оригинальные voice embeddings перемещены без изменения байтов. MIT лицензия сопутствующего кода Supertone отдельно.
- [sherpa-onnx 2.0.4](https://github.com/k2-fsa/sherpa-onnx/tree/v2.0.4): Apache-2.0, проверенные официальные NuGet managed net45 + Windows x64 binary архивы. Полный текст в `licenses/SHERPA-APACHE-2.0.txt`.
- [ONNX Runtime 1.28.2](https://github.com/microsoft/onnxruntime/tree/v1.28.2) MIT и Third Party Notices, в `licenses/ONNXRUNTIME-MIT.txt` и `licenses/ONNXRUNTIME-ThirdPartyNotices.txt`.
- Windows 11 x64, системные .NET Framework/System.Speech, WinMM, User32, DPAPI, HKCU — условия установленной Windows и её компонентов. Системные голоса не поставляются. Twitch/Yandex — условия соответствующих сервисов; облачные оплаты только по вашему разрешению.
- Не поставляются Python, Mono, системные кодеки, внешние программы, драйверы, пользовательские настройки/аудио/секреты. `prepare_assets.py` нужен лишь разработчику.

## Защитный словарь RC9

Применяется локально к озвучке, не отправляет слова или сообщения наружу. Данные не являются закрытым или официальным списком Twitch: [Community Guidelines](https://safety.twitch.tv/articles/en_US/Knowledge/Community-Guidelines), [Chat moderation](https://dev.twitch.tv/docs/chat/moderation/). Из источников ниже отбирались записи, которые подходят для локальной защиты речи, исключались обычные слова, нейтральные названия групп/медицинские термины и неоднозначные шаблоны. Добавлены вручную буквальные русские формы и фразы угроз, часть списков разделена по риску; вероятны контекстные ложные совпадения и пропуски. Категории мат/откровенная лексика отдельно, по умолчанию выключены. 788 записей, 312 активны при стандартных настройках. В `src/SafetyCatalogData.cs` для каждой записи указано происхождение.

- **LDNOOBW** — Copyright © 2012–2020 Shutterstock, Inc. [List of Dirty, Naughty, Obscene and Otherwise Bad Words](https://github.com/LDNOOBW/List-of-Dirty-Naughty-Obscene-and-Otherwise-Bad-Words/tree/5faf2ba42d7b1c0977169ec3611df25a3c08eb13), файлы `ru`, `en`, лицензия [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Использовано 299 отобранных записей, составлен новый набор, добавлена классификация. Источник предназначен для фильтрации поисковых автоподстановок, не является словарём Twitch. Изменения не подразумевают одобрение Shutterstock.
- **DSO** — [David Sojevic, profanity-list, pinned commit](https://github.com/dsojevic/profanity-list/tree/c27924319aa9bd6f917e3782b4f4b6604a50b652), MIT, 162 отобранных английских записей из `en`. Разобраны только буквальные альтернативы в отобранных дискриминационных выражениях; шаблоны, произвольные регулярные выражения, общая шкала тяжести и неоднозначные нейтральные слова не импортированы. Полный текст лицензии ниже.
- **Review** — 327 записей ручного отбора и дополнения, включая предыдущую локальную подборку, варианты, склонения и фразы угроз, не заявляется как официальный или исчерпывающий список. Собственный текст классификации и код — MIT; перечисленные сторонние данные сохраняют свои лицензии. HurtLex не включён, поскольку его ограничение NC не подходит для потенциально коммерческих стримов.

### MIT: supplementary profanity-list data

```text
MIT License

Copyright (c) 2021 David Sojevic

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Дополнительные профили RC10
Голосовые векторы для Supertonic распространяются только при наличии соответствующего разрешения/лицензии и под условиями OpenRAIL-M; MIT приложения на них не распространяется. Источник, авторство, происхождение, лицензия и утверждение разрешения предусмотрены для каждого профиля в каталоге. В изначальном каталоге нет личных сэмплов, чужих голосов или фиктивных профилей. Озвучку обозначайте как синтетическую; приложение проверяет данные и целостность, не может самостоятельно подтвердить согласие человека.

### Optional Qwen GPU (RC11)
The native Qwen worker and downloaded model/runtime have separate licensing. qwentts.cpp/GGML MIT notices and model Apache-2.0 text are embedded and installed with the optional pack; the NVIDIA CUDA and cuBLAS notices from the exact pinned wheels are installed separately. No global Python. Native DLLs from exact GitHub-attested CUDA 12.8.1 sm86/sm89/sm120a build and packaging, unmodified Microsoft-signed app-local CRT 14.44.35211.0 from VS2022 Redist (separate Microsoft terms, no global install), model conversion hashes in assets/qwen-native-lock.json. No personal or synthetic QA reference voice distributed. User must have permission for locally imported reference and identify generated output as synthetic. Development evidence is in source repository docs/QWEN-DEVELOPMENT.md.
