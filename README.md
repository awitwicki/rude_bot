# RudeBot
## Karmabot for telegram chat [@rude_chat](https://t.me/rude_chat)


[![CircleCI](https://img.shields.io/badge/Telegram-RudeChat-blue)](https://www.youtube.com/watch?v=dQw4w9WgXcQ)
![License](https://img.shields.io/badge/License-Apache%20License%202.0-blue)
![Tests](https://img.shields.io/github/stars/awitwicki/rude_bot)
![Tests](https://img.shields.io/github/languages/top/awitwicki/rude_bot)
![Tests](https://img.shields.io/badge/dotnet%20version-8.0-blue)
![Tests](https://img.shields.io/github/forks/awitwicki/rude_bot)
![Tests](https://img.shields.io/github/issues-pr/awitwicki/rude_bot)
![Tests](https://img.shields.io/github/last-commit/awitwicki/rude_bot)

![Waterfall](media/cat.jpg)

## Install

Use next environment variables:

* `RUDEBOT_TELEGRAM_TOKEN={YOUR_TOKEN}` - telegram token

    (other variables is not necessary and have default values)

* `RUDEBOT_FLOOD_TIMEOUT=10` - cooldown to allow +- karma per chat, default 30 seconds
* `RUDEBOT_DELETE_TIMEOUT=30` - time before bot messages being deleted
* `RUDEBOT_ALLOWED_CHATS=-10010101,-10000101010` - whitelist chats. If it empty or not added to envs, whitelist mode will be turned off.
* `RUDEBOT_DEEPSEEK_API_KEY=xxxxxxxxxxx` - [DeepSeek Api key](https://platform.deepseek.com/api_keys) for ai messages.
* `RUDEBOT_DEEPSEEK_MODEL_NAME=deepseek-flash` - DeepSeek model name, default `deepseek-flash`.
* `RUDEBOT_AI_DAILY_LIMIT=10` - how many AI replies one user can request per chat per 24 hours (`кіт ...` or replying to the bot), default 10. Random bot replies are not limited.
* `RUDEBOT_CREATOR_ID=123456789` - telegram user id of the bot creator. When this user triggers the AI handler (via `кіт ...` or replying to the bot), a serious helpful prompt is used instead of the default toxic one.

**Docker compose:**  create `.env` file and fill it with that variables.

## Run

```
docker-compose up --build -d
```
