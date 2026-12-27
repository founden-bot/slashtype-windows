# Slashtype for Windows：打幾個字，整段常用文字就出現

在任何應用程式打出 `/thanks` 這樣的縮寫，它會立刻換成你存好的整段文字。Word、Outlook、Teams 和瀏覽器裡都能用。介面有繁體中文。

![Slashtype 的繁體中文畫面：左邊是常用文字清單，右邊是 /thanks 會換成的內容](pictures/zh-Hant.png)

**下載**：[slashtype.co/windows](https://slashtype.co/windows?utm_source=github-zh-tw)（Windows 11，或 Windows 10 1903 以上；Intel、AMD、Arm 都可以，不需要系統管理員權限）

## 免費的部分

- 20 則常用文字，一台電腦，沒有期限，工作也可以用
- 不用註冊帳號，內容只存在你的電腦上

需要更多時才付費：常用文字無上限，最多 5 台電腦（Windows 和 Mac 可以混用），**39 美元買斷**，或每年 24 美元。[價格](https://slashtype.co/pricing?utm_source=github-zh-tw)

## 怎麼用

1. 按「新增常用文字」，填一個縮寫（例如 `/addr`）和要換成的內容，按「儲存」。
2. 在任何應用程式打出縮寫，最後一個字打完就會換成整段文字，換行也會保留。
3. 忘了縮寫？按 `Ctrl + Alt + /` 開啟快速搜尋，打幾個字找到它，按 Enter 就會插入。

![快速搜尋](pictures/zh-Hant-search.png)

**注音、倉頡等輸入法**：組字的時候 Slashtype 不會動作。請先切到英文模式再打縮寫，或直接用快速搜尋，用中文找名稱或內容都可以。

**每次都不一樣的部分**：放在方括號裡，例如 `[姓名] 您好`。插入後它會先被選取，直接輸入即可，按 Tab 跳到下一處。`{date}` 會變成今天的日期，`{clipboard}` 會變成剛才複製的內容。

**從其他工具搬過來**：第一次開啟時，它會找出傳統版 Outlook 的快速組件、Word 的自動圖文集，以及 Beeftext、AutoHotkey 和 espanso 裡的內容，讓你勾選要匯入的。TextExpander、aText 和 CSV 可以從檔案匯入。

## 先說清楚的事

- 只支援純文字，沒有格式或圖片。
- 安裝檔沒有程式碼簽署憑證，第一次開啟時 Windows 可能顯示「Windows 已保護您的電腦」。請按「其他資訊」，再按「仍要執行」。
- 為了辨識縮寫，它會看你按下的按鍵，只在記憶體中保留最近 96 個字元，不儲存也不傳送。原始碼公開在[這裡](https://github.com/founden-bot/slashtype-windows)，任何人都可以檢查。
- 以系統管理員身分執行的程式裡不能用，這是 Windows 的限制。
- 網站和付款頁目前是英文。

問題或翻譯建議：hello@slashtype.co

由 O-mega Enterprise, Inc.（美國）開發。
