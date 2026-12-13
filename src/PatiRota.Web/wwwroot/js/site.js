(() => {
    "use strict";

    const menu = document.querySelector(".mobile-menu");
    const setMenu = open => {
        document.body.classList.toggle("menu-open", open);
        menu?.setAttribute("aria-expanded", String(open));
        menu?.setAttribute("aria-label", open ? "Menüyü kapat" : "Menüyü aç");
    };
    menu?.addEventListener("click", () => setMenu(!document.body.classList.contains("menu-open")));
    document.querySelector(".sidebar-backdrop")?.addEventListener("click", () => setMenu(false));
    document.addEventListener("keydown", event => { if (event.key === "Escape") { setMenu(false); menu?.focus(); } });
    document.querySelectorAll("form[data-confirm]").forEach(form => form.addEventListener("submit", event => {
        if (!window.confirm(form.dataset.confirm)) event.preventDefault();
    }));
    const clinicDate = document.getElementById("clinic-date");
    if (clinicDate) clinicDate.textContent = new Intl.DateTimeFormat("tr-TR", { dateStyle: "long", timeZone: "Europe/Istanbul" }).format(new Date());
    document.getElementById("print-health")?.addEventListener("click", () => window.print());

    const money = value => new Intl.NumberFormat("tr-TR", { style: "currency", currency: "TRY", maximumFractionDigits: 2 }).format(value);
    async function getJson(url, signal) {
        const response = await fetch(url, { credentials: "same-origin", headers: { "Accept": "application/json" }, signal });
        if (response.status === 401) throw new Error("Oturumunuz sona erdi. Yeniden giriş yapın.");
        if (response.status === 403) throw new Error("Bu bilgileri görüntüleme yetkiniz bulunmuyor.");
        const data = await response.json().catch(() => null);
        if (!response.ok) throw new Error(data?.title || "Bilgiler alınamadı. Lütfen tekrar deneyin.");
        return data;
    }

    const appointmentForm = document.getElementById("appointment-form");
    if (appointmentForm) {
        const pet = appointmentForm.querySelector("#PetId");
        const service = appointmentForm.querySelector("#ServiceId");
        const vet = appointmentForm.querySelector("#VetId");
        const date = appointmentForm.querySelector("#slot-date");
        const starts = appointmentForm.querySelector("#StartsAt");
        const list = document.getElementById("slot-list");
        const message = document.getElementById("slot-message");
        const summary = document.getElementById("service-summary");
        const submit = appointmentForm.querySelector("button[type='submit']");
        const bookingUnavailable = submit.disabled;
        let request;

        function updateService() {
            const option = service.selectedOptions[0];
            summary.hidden = !option?.dataset.duration;
            summary.textContent = option?.dataset.duration ? `${option.dataset.duration} dakika · ${money(Number(option.dataset.price))}. Talebiniz hekim onayından sonra kesinleşir.` : "";
            [...vet.options].forEach(item => {
                if (!item.value) return;
                const available = !service.value || (item.dataset.services || "").split(",").includes(service.value);
                item.hidden = !available;
                item.disabled = !available;
            });
            if (vet.selectedOptions[0]?.disabled) vet.value = "";
            vet.disabled = ![...vet.options].some(item => item.value && !item.disabled);
            submit.disabled = bookingUnavailable || vet.disabled;
        }
        async function loadSlots() {
            request?.abort();
            request = new AbortController();
            list.replaceChildren();
            if (vet.disabled) {
                list.setAttribute("aria-busy", "false");
                message.textContent = vet.options.length > 1
                    ? "Bu hizmeti sunan aktif bir hekim yok. Başka bir hizmet seçin."
                    : "Şu anda randevu alınabilecek bir hekim yok.";
                return;
            }
            if (!pet.value || !service.value || !vet.value || !date.value) {
                list.setAttribute("aria-busy", "false");
                message.textContent = "Dostunuzu, hizmeti, hekimi ve günü seçtiğinizde müsait saatler listelenir.";
                return;
            }
            message.textContent = "Uygun saatler kontrol ediliyor…";
            list.setAttribute("aria-busy", "true");
            const currentRequest = request;
            try {
                const params = new URLSearchParams({ serviceId: service.value, vetId: vet.value, date: date.value, petId: pet.value });
                if (appointmentForm.dataset.appointmentId) params.set("excludeAppointmentId", appointmentForm.dataset.appointmentId);
                const slots = await getJson(`/api/slots?${params}`, request.signal);
                if (currentRequest !== request) return;
                message.textContent = slots.length ? `${slots.length} uygun saat bulundu. Randevu başlangıcını seçin.` : "Bu gün için uygun saat bulunamadı. Başka bir gün veya hekim seçin.";
                for (const slot of slots) {
                    const button = document.createElement("button");
                    button.type = "button";
                    button.className = "slot-button";
                    const value = slot.startsAt.slice(0, 16);
                    button.textContent = `${slot.startsAt.slice(11, 16)} – ${slot.endsAt.slice(11, 16)}`;
                    button.setAttribute("aria-label", `${slot.vetName}, ${button.textContent}`);
                    button.setAttribute("aria-pressed", String(starts.value.slice(0, 16) === value));
                    button.classList.toggle("selected", starts.value.slice(0, 16) === value);
                    button.addEventListener("click", () => {
                        starts.value = value;
                        starts.dispatchEvent(new Event("change", { bubbles: true }));
                        list.querySelectorAll("button").forEach(item => { item.classList.toggle("selected", item === button); item.setAttribute("aria-pressed", String(item === button)); });
                        message.textContent = `${slot.startsAt.slice(11, 16)} saati seçildi. Talebinizi aşağıdan kaydedebilirsiniz.`;
                    });
                    list.append(button);
                }
            } catch (error) {
                if (error.name !== "AbortError") message.textContent = error.message;
            } finally {
                if (currentRequest === request) list.setAttribute("aria-busy", "false");
            }
        }
        pet.addEventListener("change", () => { starts.value = ""; loadSlots(); });
        service.addEventListener("change", () => { starts.value = ""; updateService(); loadSlots(); });
        vet.addEventListener("change", () => { starts.value = ""; loadSlots(); });
        date.addEventListener("change", () => { starts.value = ""; loadSlots(); });
        starts.addEventListener("change", () => {
            if (starts.value && date.value !== starts.value.slice(0, 10)) { date.value = starts.value.slice(0, 10); loadSlots(); }
        });
        document.getElementById("refresh-slots").addEventListener("click", loadSlots);
        updateService();
        loadSlots();
    }

    const vetForm = document.getElementById("vet-form");
    if (vetForm) {
        const rows = document.getElementById("availability-rows");
        function renumber() {
            [...rows.children].forEach((row, index) => {
                row.querySelectorAll("input,select").forEach(input => {
                    const field = input.dataset.field || input.name.split(".").pop();
                    input.name = `Availability[${index}].${field}`;
                    input.id = `Availability_${index}__${field}`;
                });
            });
        }
        document.getElementById("add-availability").addEventListener("click", () => {
            rows.append(document.getElementById("availability-template").content.cloneNode(true));
            renumber();
            rows.lastElementChild.querySelector("select").focus();
        });
        rows.addEventListener("click", event => {
            const remove = event.target.closest(".remove-row");
            if (!remove) return;
            if (rows.children.length === 1) { window.alert("En az bir çalışma aralığı bulunmalıdır."); return; }
            remove.closest(".availability-row").remove();
            renumber();
        });
        vetForm.addEventListener("submit", event => {
            renumber();
            const serviceInputs = [...vetForm.querySelectorAll("input[name='ServiceIds']")];
            if (serviceInputs.length && !serviceInputs.some(input => input.checked)) {
                event.preventDefault();
                serviceInputs[0].setCustomValidity("En az bir hizmet seçin.");
                serviceInputs[0].reportValidity();
            }
            for (const row of rows.children) {
                const start = row.querySelector("[name$='.StartTime']");
                const end = row.querySelector("[name$='.EndTime']");
                end.setCustomValidity(end.value <= start.value ? "Bitiş saati başlangıçtan sonra olmalıdır." : "");
                if (!end.checkValidity()) { event.preventDefault(); end.reportValidity(); break; }
            }
        });
        vetForm.addEventListener("input", () => vetForm.querySelectorAll("input").forEach(input => input.setCustomValidity("")));
    }

    // jQuery Validation sets novalidate, so custom field errors must also stop submission.
    function validateTogether(fields, target, message) {
        const update = () => target.setCustomValidity(message());
        fields.forEach(field => field.addEventListener("change", update));
        target.form.addEventListener("submit", event => {
            update();
            if (!event.defaultPrevented && !target.reportValidity()) event.preventDefault();
        });
        update();
    }

    const days = [...document.querySelectorAll("input[name='OpenDays']")];
    if (days.length) {
        validateTogether(days, days[0], () => days.some(day => day.checked) ? "" : "En az bir çalışma günü seçin.");
    }
    const given = document.getElementById("GivenOn"), next = document.getElementById("NextDueOn");
    if (given && next) {
        validateTogether([given, next], next, () => given.value && next.value && next.value <= given.value
            ? "Sonraki doz tarihi uygulama tarihinden sonra olmalıdır." : "");
    }
    const opening = document.getElementById("OpeningTime"), closing = document.getElementById("ClosingTime");
    if (opening && closing) {
        validateTogether([opening, closing], closing, () => opening.value && closing.value && closing.value <= opening.value
            ? "Kapanış saati açılış saatinden sonra olmalıdır." : "");
    }

    const reportForm = document.getElementById("report-filter");
    if (reportForm) {
        const panel = document.getElementById("report-panel");
        const error = document.getElementById("report-error");
        const loading = document.getElementById("report-loading");
        const tbody = document.getElementById("report-rows");
        const exportButton = document.getElementById("report-export");
        const exportNote = document.getElementById("report-export-note");
        let request;
        let exportUrl;

        function clearReport() {
            tbody.replaceChildren();
            ["report-count", "report-completed", "report-revenue"].forEach(id => document.getElementById(id).textContent = "—");
        }
        function invalidateReport(message) {
            request?.abort();
            request = null;
            exportUrl = null;
            exportButton.disabled = true;
            panel.setAttribute("aria-busy", "false");
            loading.hidden = true;
            error.hidden = true;
            clearReport();
            exportNote.textContent = message;
        }
        async function loadReport() {
            invalidateReport("Rapor hazırlanıyor…");
            const from = reportForm.elements.from.value, to = reportForm.elements.to.value, serviceId = reportForm.elements.serviceId.value;
            if (from && to && from > to) {
                error.textContent = "Başlangıç tarihi bitiş tarihinden sonra olamaz."; error.hidden = false;
                exportNote.textContent = "Rapor için geçerli bir tarih aralığı seçin.";
                return;
            }
            request = new AbortController();
            const currentRequest = request;
            panel.setAttribute("aria-busy", "true"); loading.hidden = false;
            try {
                const params = new URLSearchParams();
                if (from) params.set("from", from);
                if (to) params.set("to", to);
                if (serviceId) params.set("serviceId", serviceId);
                const rows = await getJson(`/api/reports?${params}`, currentRequest.signal);
                if (currentRequest !== request) return;
                const max = Math.max(1, ...rows.map(row => row.appointmentCount));
                let count = 0, completed = 0, revenue = 0;
                for (const item of rows) {
                    count += item.appointmentCount; completed += item.completedCount; revenue += item.revenue;
                    const row = document.createElement("tr");
                    const name = document.createElement("td");
                    name.textContent = item.serviceName;
                    const bar = document.createElement("div"); bar.className = "report-bar"; bar.setAttribute("aria-hidden", "true");
                    const fill = document.createElement("span"); fill.style.width = `${item.appointmentCount / max * 100}%`; bar.append(fill); name.append(bar); row.append(name);
                    for (const value of [item.appointmentCount, item.completedCount, money(item.revenue)]) { const cell = document.createElement("td"); cell.textContent = value; row.append(cell); }
                    tbody.append(row);
                }
                document.getElementById("report-count").textContent = count;
                document.getElementById("report-completed").textContent = completed;
                document.getElementById("report-revenue").textContent = money(revenue);
                if (!rows.length) { const row = document.createElement("tr"); const cell = document.createElement("td"); cell.colSpan = 4; cell.className = "empty-inline"; cell.textContent = "Bu aralıkta raporlanacak hizmet bulunmuyor."; row.append(cell); tbody.append(row); }
                exportUrl = `/api/reports/export?${params}`;
                exportButton.disabled = false;
                exportNote.textContent = "CSV dosyası ekrandaki raporun tarih ve hizmet filtreleriyle indirilir.";
            } catch (exception) {
                if (currentRequest === request && exception.name !== "AbortError") {
                    clearReport(); error.textContent = exception.message; error.hidden = false;
                    exportNote.textContent = "CSV indirmek için raporu yeniden yükleyin.";
                }
            } finally {
                if (currentRequest === request) { panel.setAttribute("aria-busy", "false"); loading.hidden = true; }
            }
        }
        const filtersChanged = () => invalidateReport("Filtreler değişti. Güncel sonuçlar için Raporu getir düğmesine basın.");
        reportForm.addEventListener("input", filtersChanged);
        reportForm.addEventListener("change", filtersChanged);
        reportForm.addEventListener("submit", event => { event.preventDefault(); loadReport(); });
        reportForm.addEventListener("reset", () => {
            invalidateReport("Tüm zamanların raporu hazırlanıyor…");
            setTimeout(loadReport, 0);
        });
        exportButton.addEventListener("click", () => { if (!exportButton.disabled && exportUrl) window.location.assign(exportUrl); });
        loadReport();
    }
})();
