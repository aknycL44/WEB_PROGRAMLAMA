"use strict";
const tokenForm = document.querySelector("#token-form");
if (tokenForm) {
    const message = document.querySelector("#token-message");
    const password = document.querySelector("#token-password");
    const result = document.querySelector("#token-result");
    const output = document.querySelector("#access-token");
    tokenForm.addEventListener("submit", async event => {
        event.preventDefault();
        const button = tokenForm.querySelector("button");
        button.disabled = true; message.textContent = "Anahtar oluşturuluyor…";
        result.hidden = true; output.value = "";
        try {
            const response = await fetch("/api/auth/token", { method: "POST", headers: { "Content-Type": "application/json" }, credentials: "omit", body: JSON.stringify({ email: tokenForm.dataset.email, password: password.value }) });
            const data = await response.json();
            if (!response.ok) throw new Error(data.title || "Anahtar oluşturulamadı. Bilgilerinizi kontrol edin.");
            output.value = data.accessToken; result.hidden = false;
            message.textContent = "Anahtar hazır. Geçerlilik süresi: 1 saat.";
        } catch (error) { message.textContent = error.message; }
        finally { password.value = ""; button.disabled = false; }
    });
    document.querySelector("#copy-token").addEventListener("click", async () => {
        try { await navigator.clipboard.writeText(output.value); message.textContent = "Anahtar kopyalandı."; }
        catch { output.select(); message.textContent = "Anahtarı Ctrl+C ile kopyalayabilirsiniz."; }
    });
    window.addEventListener("pagehide", () => { output.value = ""; password.value = ""; result.hidden = true; });
}
