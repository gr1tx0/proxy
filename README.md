Как запускать
В cmd заходите в директорию C:\Users\user\.config\opencode\ptnad-proxy и прописываете команду, см ниже
```text
ptnad-proxy.exe 18080 192.168.215.60 443
                  │         │          │
                  │         │          └─ Порт сервера PT NAD (443 = HTTPS)
                  │         └─ IP сервера PT NAD
                  └─ Локальный порт для прослушивания
```
