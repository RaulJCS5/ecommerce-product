export function createAdminPanel({ api, getAccount, isLocal, editProduct, refreshCatalog, node, euros, statusNames, paymentNames }) {
    const $ = selector => document.querySelector(selector);
    const pages = { products: 1, orders: 1, accounts: 1, stock: 1 };
    const accountDialog = $("#admin-account-dialog");
    const orderDialog = $("#admin-order-dialog");
    const stockDialog = $("#admin-stock-dialog");
    const stockDateFormat = new Intl.DateTimeFormat("pt-PT", { dateStyle: "short", timeStyle: "short" });
    const movementNames = ["", "Stock inicial", "Ajuste manual", "Encomenda", "Cancelamento"];
    let view = "products", customerId, selectedUser, selectedOrder, resettingPassword = false;
    let stockProductId, stockQuantity;

    function message(target, text, error = false) {
        target.hidden = !text;
        target.textContent = text || "";
        target.dataset.error = error;
    }

    function handle(action, target = $("#admin-status")) {
        return async event => {
            event?.preventDefault();
            if (getAccount()?.role !== "Admin") return;
            message(target, "");
            const submitter = event?.submitter;
            if (submitter) submitter.disabled = true;
            try { await action(event); }
            catch (error) { message(target, error.message || "Não foi possível concluir a operação.", true); }
            finally { if (submitter) submitter.disabled = false; }
        };
    }

    function action(text, callback, options = {}) {
        const element = node("button", text, options.className);
        element.type = "button";
        element.addEventListener("click", handle(callback, options.target));
        return element;
    }

    function queryFor(section) {
        const query = new URLSearchParams({ pageNumber: pages[section], pageSize: 10 });
        for (const [key, value] of new FormData($("#admin-" + section + "-filter"))) {
            if (value) query.set(key, value);
        }
        if (section === "orders" && customerId) query.set("customerId", customerId);
        return query;
    }

    function renderPager(section, result, reload) {
        const previous = action("Anterior", async () => { pages[section]--; await reload(); });
        const next = action("Seguinte", async () => { pages[section]++; await reload(); });
        previous.disabled = result.pageNumber <= 1;
        const last = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
        next.disabled = result.pageNumber >= last;
        const label = node("span", result.totalCount + " resultados · Página " + result.pageNumber + " de " + last);
        label.setAttribute("role", "status");
        $('[data-admin-pager="' + section + '"]').replaceChildren(previous, label, next);
    }

    async function overview() {
        const account = getAccount();
        const data = await api("/api/admin/dashboard");
        if (account !== getAccount()) return;
        $("#admin-stats").replaceChildren(...[
            ["Utilizadores", data.totalUsers], ["Perfis de cliente", data.totalCustomers],
            ["Produtos", data.totalProducts], ["Encomendas", data.totalOrders],
            ["Pendentes", data.pendingOrders], ["Total de encomendas entregues", euros.format(data.totalRevenue)]
        ].map(([label, value]) => {
            const metric = node("div");
            metric.append(node("dt", label), node("dd", value));
            return metric;
        }));
    }

    async function products() {
        const account = getAccount();
        const [categories, result] = await Promise.all([
            api("/api/categories"), api("/api/admin/products/page?" + queryFor("products"))
        ]);
        if (account !== getAccount()) return;
        const field = $("#product-form").elements.categoryId;
        const selected = field.value;
        const previous = field.selectedOptions[0];
        field.replaceChildren(...categories.map(category => new Option(category.name, category.id)));
        if (previous && !categories.some(category => String(category.id) === selected)) field.add(previous);
        if ([...field.options].some(option => option.value === selected)) field.value = selected;
        const list = $("#admin-products");
        list.replaceChildren(...result.items.map(product => {
            const row = node("li");
            const actions = node("div", null, "actions");
            actions.append(action("Editar " + product.name, () => {
                if (![...field.options].some(option => Number(option.value) === product.categoryId)) {
                    field.add(new Option(product.categoryName || "Categoria #" + product.categoryId, product.categoryId));
                }
                editProduct(product);
            }), action("Histórico de " + product.name, () => openStock(product.id)), action("Eliminar", async () => {
                if (!confirm("Eliminar o produto " + product.name + "?")) return;
                await api("/api/products/" + product.id, { method: "DELETE" });
                await products();
                await refreshCatalog();
                message($("#admin-status"), "Produto eliminado.");
            }, { className: "danger" }));
            row.append(node("strong", product.name), node("p",
                [product.sku, euros.format(product.price), "Stock: " + product.stockQuantity,
                    product.isActive ? "Ativo" : "Inativo"].filter(Boolean).join(" · ")), actions);
            return row;
        }));
        if (!result.items.length) list.append(node("li", "Sem produtos nesta página."));
        renderPager("products", result, products);
    }

    async function openStock(productId) {
        stockProductId = productId;
        pages.stock = 1;
        $("#admin-stock-filter").reset();
        $("#admin-stock-adjustment-form").reset();
        $("#admin-stock-adjustment").open = false;
        message($("#admin-stock-message"), "");
        await stockHistory();
        if (stockProductId === productId && !stockDialog.open) stockDialog.showModal();
    }

    async function stockHistory() {
        const account = getAccount();
        const id = stockProductId;
        const { summary, movements } = await api("/api/admin/products/" + id + "/stock-movements?" + queryFor("stock"));
        if (account !== getAccount() || id !== stockProductId) return;
        stockQuantity = summary.currentStock;
        $("#admin-stock-title").textContent = "Histórico de stock — " + summary.productName;
        $("#admin-stock-current").textContent = stockQuantity;
        $("#admin-stock-opening").textContent = summary.openingBalance;
        $("#admin-stock-adjustment-form").elements.stockQuantity.value = stockQuantity;

        const rows = movements.items.map(movement => {
            const row = node("tr");
            const delta = movement.quantityChanged;
            const reference = [movement.orderNumber, movement.note].filter(Boolean).join(" · ");
            row.append(node("td", stockDateFormat.format(new Date(movement.occurredAtUtc))),
                node("td", movementNames[movement.reason]),
                node("td", (delta > 0 ? "+" : "") + delta),
                node("td", movement.stockBefore + " → " + movement.stockAfter),
                node("td", movement.actorUsername ?? "—"), node("td", reference || "—"));
            return row;
        });
        if (!rows.length) {
            const row = node("tr");
            const cell = node("td", "Nenhum movimento encontrado.");
            cell.colSpan = 6;
            row.append(cell);
            rows.push(row);
        }
        $("#admin-stock-movements").replaceChildren(...rows);
        renderPager("stock", movements, stockHistory);
    }

    async function orders() {
        const account = getAccount();
        const result = await api("/api/admin/orders/page?" + queryFor("orders"));
        if (account !== getAccount()) return;
        $("#admin-clear-customer").hidden = !customerId;
        const list = $("#admin-orders");
        list.replaceChildren(...result.items.map(order => {
            const row = node("li");
            row.append(node("strong", order.orderNumber), node("p", [order.customerName, statusNames[order.status],
                paymentNames[order.paymentStatus], euros.format(order.totalAmount)].filter(Boolean).join(" · ")),
                action("Ver encomenda " + order.orderNumber, () => openOrder(order.id)));
            return row;
        }));
        if (!result.items.length) list.append(node("li", "Sem encomendas nesta página."));
        renderPager("orders", result, orders);
    }

    async function openOrder(id) {
        const account = getAccount();
        const order = await api("/api/admin/orders/" + id);
        if (account !== getAccount()) return;
        selectedOrder = order;
        $("#admin-order-title").textContent = order.orderNumber;
        $("#admin-order-summary").textContent = [
            order.customerName, statusNames[order.status], paymentNames[order.paymentStatus], euros.format(order.totalAmount)
        ].filter(Boolean).join(" · ");
        $("#admin-order-items").replaceChildren(...order.orderItems.map(item => node("li",
            item.quantity + " × " + (item.productName || "Produto #" + item.productId) + " · " + euros.format(item.totalPrice))));
        const form = $("#admin-order-form");
        const editable = [1, 2].includes(order.status) && order.paymentStatus !== 1;
        form.elements.shippingAddress.value = order.shippingAddress ?? "";
        form.elements.notes.value = order.notes ?? "";
        form.elements.shippingAddress.readOnly = form.elements.notes.readOnly = !editable;
        $("#admin-save-order").hidden = !editable;
        const target = $("#admin-order-message");
        message(target, "");
        const actions = $("#admin-order-actions");
        actions.replaceChildren();
        const next = { 1: "Preparar", 2: "Expedir", 3: "Marcar como entregue" }[order.status];
        async function setStatus(status) {
            if (status === 5 && !confirm("Cancelar esta encomenda?")) return;
            await api("/api/admin/orders/" + id + "/status", { method: "PATCH", data: status });
            await openOrder(id);
            await orders();
            await refreshCatalog();
            message(target, "Estado atualizado.");
        }
        if (next && order.paymentStatus !== 1) actions.append(action(next, () => setStatus(order.status + 1), { target }));
        if ([1, 2].includes(order.status) && (order.paymentStatus == null || (order.paymentStatus === 1 && order.isSimulatedPayment))) {
            actions.append(action("Cancelar encomenda", () => setStatus(5), { target, className: "danger" }));
        }
        if (isLocal() && order.status === 5 && (order.paymentStatus == null || order.isSimulatedPayment)) {
            actions.append(action("Eliminar encomenda de teste", async () => {
                if (!confirm("Eliminar definitivamente esta encomenda de teste cancelada?")) return;
                await api("/api/admin/orders/" + id, { method: "DELETE" });
                orderDialog.close();
                await orders();
                message($("#admin-status"), "Encomenda de teste eliminada.");
            }, { target, className: "danger" }));
        }
        if (!orderDialog.open) orderDialog.showModal();
    }

    async function accounts() {
        const account = getAccount();
        const result = await api("/api/admin/users/page?" + queryFor("accounts"));
        if (account !== getAccount()) return;
        const list = $("#admin-accounts");
        list.replaceChildren(...result.items.map(user => {
            const row = node("tr");
            const actions = node("td");
            actions.append(action("Gerir " + user.username, () => openUser(user.id)));
            row.append(node("th", user.username), node("td", user.email),
                node("td", user.role === "Admin" ? "Administrador" : "Cliente"),
                node("td", user.isActive ? "Ativo" : "Inativo"), actions);
            row.firstElementChild.scope = "row";
            return row;
        }));
        if (!result.items.length) {
            const row = node("tr");
            const cell = node("td", "Nenhum utilizador nesta página.");
            cell.colSpan = 5;
            row.append(cell);
            list.append(row);
        }
        renderPager("accounts", result, accounts);
    }

    function clearGeneratedPassword() {
        $("#admin-generated-password").textContent = "";
        $("#admin-generated-section").hidden = true;
    }

    async function openUser(id) {
        const account = getAccount();
        const details = await api("/api/admin/users/" + id);
        if (account !== getAccount()) return;
        const { user, customer } = details;
        selectedUser = details;
        $("#admin-account-title").textContent = user.username;
        $("#admin-account-meta").textContent = [
            user.role === "Admin" ? "Administrador" : "Cliente", user.isActive ? "Ativo" : "Inativo",
            user.lastLoginAt ? "Último acesso " + new Date(user.lastLoginAt).toLocaleString("pt-PT") : "Sem acessos registados"
        ].join(" · ");
        const target = $("#admin-account-message");
        message(target, "");
        clearGeneratedPassword();
        const form = $("#admin-account-form");
        for (const field of ["firstName", "lastName", "email"]) form.elements[field].value = user[field] ?? "";
        const profile = $("#admin-profile-form");
        profile.hidden = !customer;
        if (customer) {
            for (const field of ["phoneNumber", "country", "city", "postalCode", "address"])
                profile.elements[field].value = customer[field] ?? "";
        }
        $("#admin-profile-summary").textContent = customer ? customer.numberOfOrders + " encomendas associadas." : "Sem perfil de cliente.";
        $("#admin-delete-profile").hidden = !customer || customer.numberOfOrders > 0;
        const actions = $("#admin-account-actions");
        actions.replaceChildren();
        if (user.id !== account.id) {
            const patchUser = (path, data, success) => async () => {
                if (!confirm("Confirmas esta alteração à conta de " + user.username + "?")) return;
                await api("/api/admin/users/" + id + path, { method: "PATCH", data });
                await openUser(id);
                await accounts();
                message(target, success);
            };
            const role = user.role === "Admin" ? "User" : "Admin";
            actions.append(action(user.isActive ? "Desativar conta" : "Reativar conta",
                patchUser("/status", { isActive: !user.isActive }, "Estado da conta atualizado."), { target }),
            action(role === "Admin" ? "Tornar administrador" : "Tornar cliente",
                patchUser("/role", { role }, "Papel da conta atualizado."), { target }));
            if (isLocal() && user.isActive) actions.append(action("Redefinir palavra-passe", async event => {
                if (resettingPassword || !confirm("Gerar uma nova palavra-passe e terminar as sessões de " + user.username + "?")) return;
                resettingPassword = true;
                const resetButton = event.currentTarget;
                resetButton.disabled = true;
                const close = accountDialog.querySelector('[method="dialog"] button');
                close.disabled = true;
                clearGeneratedPassword();
                try {
                    const reset = await api("/api/admin/users/" + id + "/password/reset", { method: "POST" });
                    $("#admin-generated-password").textContent = reset.password;
                    $("#admin-generated-section").hidden = false;
                } finally {
                    resettingPassword = false;
                    close.disabled = false;
                    resetButton.disabled = false;
                }
            }, { target }));
            if (!customer || customer.numberOfOrders === 0) actions.append(action("Eliminar utilizador", async () => {
                if (!confirm("Eliminar definitivamente a conta e o perfil de " + user.username + "?")) return;
                await api("/api/admin/users/" + id, { method: "DELETE" });
                accountDialog.close();
                await accounts();
                message($("#admin-status"), "Utilizador eliminado.");
            }, { target, className: "danger" }));
        }
        if (!accountDialog.open) accountDialog.showModal();
    }

    async function reviews() {
        const account = getAccount();
        const pending = await api("/api/admin/reviews/pending");
        if (account !== getAccount()) return;
        const list = $("#admin-reviews");
        list.replaceChildren(...pending.map(review => {
            const row = node("li");
            const actions = node("div", null, "actions");
            row.append(node("strong", review.product?.name || "Produto #" + review.productId),
                node("p", review.customerName + " · " + review.rating + "/5"));
            if (review.comment) row.append(node("p", review.comment));
            actions.append(action("Publicar avaliação", async () => {
                await api("/api/admin/reviews/bulk-approve", { method: "PATCH", data: { reviewIds: [review.id], approve: true } });
                await reviews();
                await refreshCatalog();
                message($("#admin-status"), "Avaliação publicada.");
            }), action("Eliminar avaliação", async () => {
                if (!confirm("Eliminar esta avaliação?")) return;
                await api("/api/products/" + review.productId + "/reviews/" + review.id, { method: "DELETE" });
                await reviews();
            }, { className: "danger" }));
            row.append(actions);
            return row;
        }));
        if (!pending.length) list.append(node("li", "Sem avaliações pendentes."));
    }

    const loaders = { overview, products, orders, accounts, reviews };

    async function select(section) {
        view = section;
        for (const area of Object.keys(loaders)) {
            $("#admin-" + area + "-view").hidden = area !== section;
            $('[data-admin-view="' + area + '"]').setAttribute("aria-pressed", String(area === section));
        }
        await loaders[section]();
    }

    document.querySelectorAll("[data-admin-view]").forEach(entry =>
        entry.addEventListener("click", handle(() => select(entry.dataset.adminView))));
    for (const section of ["products", "orders", "accounts"]) {
        $("#admin-" + section + "-filter").addEventListener("submit", handle(async () => {
            pages[section] = 1;
            await loaders[section]();
        }));
    }
    $("#admin-stock-filter").addEventListener("submit", handle(async () => {
        pages.stock = 1;
        await stockHistory();
    }, $("#admin-stock-message")));
    $("#admin-stock-adjustment-form").addEventListener("submit", handle(async event => {
        const id = stockProductId;
        const form = event.currentTarget;
        const data = {
            stockQuantity: form.elements.stockQuantity.valueAsNumber,
            expectedStockQuantity: stockQuantity,
            note: form.elements.note.value
        };
        await api("/api/products/" + id + "/stock", { method: "PATCH", data });
        if (id !== stockProductId) return;
        form.elements.note.value = "";
        pages.stock = 1;
        $("#admin-stock-filter").reset();
        await stockHistory();
        await products();
        await refreshCatalog();
        message($("#admin-stock-message"), "Stock atualizado.");
    }, $("#admin-stock-message")));
    $("#refresh-admin").addEventListener("click", handle(() => loaders[view]()));
    $("#admin-clear-customer").addEventListener("click", handle(async () => { customerId = null; pages.orders = 1; await orders(); }));
    $("#admin-customer-orders").addEventListener("click", handle(async () => {
        customerId = selectedUser.customer.id;
        pages.orders = 1;
        $("#admin-orders-filter").reset();
        accountDialog.close();
        await select("orders");
    }, $("#admin-account-message")));
    $("#admin-account-form").addEventListener("submit", handle(async event => {
        const id = selectedUser.user.id;
        const data = Object.fromEntries(new FormData(event.currentTarget));
        await api("/api/admin/users/" + id, { method: "PUT", data });
        await openUser(id);
        await accounts();
        message($("#admin-account-message"), "Conta guardada.");
    }, $("#admin-account-message")));
    $("#admin-profile-form").addEventListener("submit", handle(async event => {
        const { user, customer } = selectedUser;
        const data = Object.fromEntries(new FormData(event.currentTarget));
        await api("/api/admin/customers/" + customer.id, { method: "PUT", data });
        await openUser(user.id);
        message($("#admin-account-message"), "Perfil guardado.");
    }, $("#admin-account-message")));
    $("#admin-delete-profile").addEventListener("click", handle(async () => {
        if (!confirm("Eliminar o perfil de cliente e manter a conta?")) return;
        const { user, customer } = selectedUser;
        await api("/api/customers/" + customer.id, { method: "DELETE" });
        await openUser(user.id);
        message($("#admin-account-message"), "Perfil eliminado.");
    }, $("#admin-account-message")));
    $("#admin-order-form").addEventListener("submit", handle(async event => {
        const { id, status } = selectedOrder;
        const data = { ...Object.fromEntries(new FormData(event.currentTarget)), status };
        await api("/api/orders/" + id, { method: "PUT", data });
        await openOrder(id);
        await orders();
        message($("#admin-order-message"), "Detalhes guardados.");
    }, $("#admin-order-message")));
    $("#admin-copy-password").addEventListener("click", handle(async () => {
        await navigator.clipboard.writeText($("#admin-generated-password").textContent);
        message($("#admin-account-message"), "Palavra-passe copiada.");
    }, $("#admin-account-message")));
    accountDialog.addEventListener("cancel", event => { if (resettingPassword) event.preventDefault(); });
    accountDialog.addEventListener("close", () => { selectedUser = null; clearGeneratedPassword(); });
    orderDialog.addEventListener("close", () => { selectedOrder = null; });
    stockDialog.addEventListener("close", () => {
        stockProductId = stockQuantity = null;
        $("#admin-stock-movements").replaceChildren();
        $("#admin-stock-adjustment-form").reset();
    });

    return {
        open: () => select("products"),
        refresh: () => loaders[view](),
        clear() {
            if (accountDialog.open) accountDialog.close();
            if (orderDialog.open) orderDialog.close();
            if (stockDialog.open) stockDialog.close();
            clearGeneratedPassword();
            customerId = selectedUser = selectedOrder = null;
            for (const section of Object.keys(pages)) {
                pages[section] = 1;
                $("#admin-" + section + "-filter").reset();
            }
            for (const selector of ["#admin-stats", "#admin-accounts", "#admin-products", "#admin-orders", "#admin-reviews", "#admin-order-items"]) {
                $(selector).replaceChildren();
            }
            $("#admin-account-form").reset();
            $("#admin-profile-form").reset();
            $("#admin-order-form").reset();
            for (const selector of ["#admin-account-title", "#admin-account-meta", "#admin-profile-summary", "#admin-order-title", "#admin-order-summary"]) {
                $(selector).textContent = "";
            }
            $("#admin-account-actions").replaceChildren();
            $("#admin-order-actions").replaceChildren();
            message($("#admin-status"), "");
        }
    };
}
