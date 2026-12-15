import { createAdminPanel } from "./admin.js";

const $ = selector => document.querySelector(selector);
const euros = new Intl.NumberFormat("pt-PT", { style: "currency", currency: "EUR" });
const statusNames = ["", "Pendente", "Em preparação", "Expedida", "Entregue", "Cancelada"];
const paymentNames = ["", "A aguardar pagamento", "Pago", "Sessão expirada"];
const storage = {
    get(key, fallback) {
        try { return JSON.parse(sessionStorage.getItem(key)) ?? fallback; }
        catch { return fallback; }
    },
    set(key, value) { sessionStorage.setItem(key, JSON.stringify(value)); }
};

let token, account, profile, editingProduct, search = "", page = 1;
let configuration = {};
let simulation, simulationBusy = false;
const products = new Map();
const cart = new Map(storage.get("ecommerce-cart", []));

function node(tag, label, className) {
    const element = document.createElement(tag);
    if (label != null) element.textContent = label;
    if (className) element.className = className;
    return element;
}

function button(label, action, className) {
    const element = node("button", label, className);
    element.type = "button";
    element.addEventListener("click", () => void run(action));
    return element;
}

function notify(message, error = false) {
    const notice = $("#notice");
    notice.hidden = !message;
    notice.textContent = message;
    notice.dataset.error = error;
}

async function run(action) {
    try { await action(); }
    catch (error) { notify(error.message || "Ocorreu um erro. Tenta novamente.", true); }
}

async function api(path, { method = "GET", data, key } = {}) {
    const headers = { Accept: "application/json" };
    if (token) headers.Authorization = "Bearer " + token;
    if (data !== undefined) headers["Content-Type"] = "application/json";
    if (key) headers["Idempotency-Key"] = key;
    const response = await fetch(path, { method, headers, body: data === undefined ? undefined : JSON.stringify(data) });
    const raw = await response.text();
    let value;
    if (raw) {
        try { value = JSON.parse(raw); }
        catch { value = raw; }
    }
    if (!response.ok) {
        const message = typeof value === "string" ? value : value?.title;
        throw Object.assign(new Error(message || "Pedido falhou (" + response.status + ")."), { status: response.status });
    }
    return value;
}

function submit(selector, action) {
    $(selector).addEventListener("submit", event => {
        event.preventDefault();
        const form = event.currentTarget;
        const state = Object.fromEntries(new FormData(form));
        if (event.submitter) event.submitter.disabled = true;
        void run(async () => {
            try { await action(state, form); }
            finally { if (event.submitter) event.submitter.disabled = false; }
        });
    });
}

function showAccount(show = true) {
    $("#account").hidden = !show;
    $("#account-toggle").setAttribute("aria-expanded", String(show));
    if (show) $("#account").scrollIntoView({ block: "nearest" });
}

function showCart(show) {
    $("#cart").hidden = !show;
    $("#store-layout").classList.toggle("cart-hidden", !show);
    $("#cart-toggle").setAttribute("aria-expanded", String(show));
}

function rememberCart() {
    storage.set("ecommerce-cart", [...cart]);
    renderCart();
}

function productCard(product) {
    const card = node("li", null, "product");
    const media = node("div", product.name.trim().slice(0, 1).toUpperCase(), "product-image");
    if (product.imageUrl) {
        const url = new URL(product.imageUrl, location.href);
        if (["http:", "https:"].includes(url.protocol)) {
            const image = node("img");
            image.alt = "";
            image.loading = "lazy";
            image.addEventListener("error", () => image.remove(), { once: true });
            image.addEventListener("load", () => {
                if (media.firstChild?.nodeType === Node.TEXT_NODE) media.firstChild.remove();
            }, { once: true });
            image.src = url.href;
            media.append(image);
        }
    }
    media.setAttribute("aria-hidden", "true");
    const body = node("div", null, "product-body");
    body.append(node("h2", product.name));
    if (product.description) body.append(node("p", product.description));
    const row = node("div", null, "actions");
    const add = button(product.stockQuantity > 0 ? "Adicionar" : "Esgotado", () => {
        const quantity = (cart.get(product.id) ?? 0) + 1;
        if (quantity > Math.min(product.stockQuantity, 1000)) {
            notify("O carrinho atingiu o stock disponível para este produto.", true);
            return;
        }
        cart.set(product.id, quantity);
        rememberCart();
        showCart(true);
        notify("Produto adicionado ao carrinho.");
    }, "strong");
    add.disabled = product.stockQuantity < 1;
    row.append(node("strong", euros.format(product.price)), add);
    body.append(row);
    card.append(media, body);
    return card;
}

async function loadProducts(reset = true) {
    if (reset) {
        page = 1;
        $("#products").replaceChildren();
    }
    const query = new URLSearchParams({ pageNumber: page, pageSize: 12, searchQuery: search });
    const entries = await api("/api/products?" + query);
    const active = entries.filter(product => product.isActive);
    active.forEach(product => products.set(product.id, product));
    $("#products").append(...active.map(productCard));
    $("#catalog-state").hidden = $("#products").childElementCount > 0;
    $("#catalog-state").textContent = "Nenhum produto encontrado.";
    $("#more").hidden = entries.length < 12;
    renderCart();
}

function renderCart() {
    const list = $("#cart-items");
    list.replaceChildren();
    let total = 0;
    for (const [id, quantity] of cart) {
        const product = products.get(id);
        if (product) total += product.price * quantity;
        const item = node("li");
        const name = product?.name ?? "Produto #" + id;
        item.append(node("strong", name));
        const actions = node("div", null, "actions");
        const input = node("input", null, "qty");
        input.type = "number";
        input.min = "1";
        input.max = String(Math.max(1, Math.min(product?.stockQuantity ?? 1000, 1000)));
        input.value = quantity;
        input.setAttribute("aria-label", "Quantidade de " + name);
        input.addEventListener("change", () => {
            if (!input.reportValidity() || !Number.isInteger(input.valueAsNumber)) {
                input.value = quantity;
                return;
            }
            cart.set(id, input.valueAsNumber);
            rememberCart();
        });
        actions.append(input, button("Remover", () => { cart.delete(id); rememberCart(); }));
        item.append(actions);
        list.append(item);
    }
    if (!cart.size) list.append(node("li", "O carrinho está vazio."));
    $("#cart-count").textContent = [...cart.values()].reduce((sum, quantity) => sum + quantity, 0);
    $("#cart-total").textContent = euros.format(total);
    $("#checkout").hidden = !cart.size || (!configuration.checkoutEnabled && !configuration.localLogin);
    $("#checkout-submit").textContent = configuration.simulatedCheckout ? "Simular pagamento" :
        configuration.checkoutEnabled ? "Ir para pagamento" : "Criar encomenda de teste";
    $("#checkout-status").textContent = cart.size && !configuration.checkoutEnabled
        ? (configuration.localLogin ? "Pagamento indisponível. Podes criar uma encomenda local de teste." : "Pagamento indisponível.") : "";
}

async function fetchProfile() {
    try { profile = await api("/api/customers/my-profile"); }
    catch (error) {
        if (error.status !== 404) throw error;
        profile = null;
    }
}

async function loadOrders() {
    const list = $("#order-list");
    if (!profile) {
        list.replaceChildren(node("li", "As encomendas aparecem aqui depois de criares o perfil no checkout."));
        return;
    }
    const orders = await api("/api/orders/my-orders");
    list.replaceChildren(...orders.map(orderRow));
    if (!orders.length) list.append(node("li", "Ainda não tens encomendas."));
    const saved = storage.get("ecommerce-checkout", null);
    if (saved?.userId === account.id && orders.some(order => order.id === saved.orderId && order.paymentStatus === 2)) {
        for (const [productId, quantity] of saved.items ?? []) {
            const remaining = (cart.get(productId) ?? 0) - quantity;
            if (remaining > 0) cart.set(productId, remaining);
            else cart.delete(productId);
        }
        storage.set("ecommerce-checkout", null);
        rememberCart();
    }
}

function orderRow(order) {
    const item = node("li");
    item.append(node("strong", order.orderNumber), node("p",
        [statusNames[order.status], paymentNames[order.paymentStatus], euros.format(order.totalAmount)]
            .filter(Boolean).join(" · ")));
    if (order.paymentStatus === 1 && configuration.checkoutEnabled) {
        item.append(button("Retomar pagamento", async () => {
            const checkout = await api("/api/checkout/" + order.id);
            if (openCheckout(checkout)) return;
            await loadOrders();
            await loadProducts();
            throw new Error("A sessão já não está disponível.");
        }));
    } else if ([1, 2].includes(order.status) && !order.paymentStatus) {
        item.append(button("Cancelar encomenda", async () => {
            await api("/api/orders/" + order.id + "/cancel", { method: "PATCH" });
            await loadOrders();
            await loadProducts();
        }));
    }
    return item;
}

function openCheckout(checkout) {
    if (checkout.paymentStatus !== 1) return false;
    if (checkout.simulated) {
        simulation = checkout;
        $("#simulator-order").textContent = "#" + checkout.orderId;
        $("#simulator-total").textContent = euros.format(checkout.totalAmount);
        $("#simulator-status").hidden = true;
        $("#payment-simulator").showModal();
        return true;
    }
    if (!checkout.checkoutUrl) return false;
    location.assign(checkout.checkoutUrl);
    return true;
}

async function simulatePayment(outcome) {
    if (!simulation || simulationBusy) return;
    simulationBusy = true;
    const buttons = $("#payment-simulator").querySelectorAll("button");
    const status = $("#simulator-status");
    buttons.forEach(button => { button.disabled = true; });
    status.hidden = true;
    try {
        const result = await api("/api/checkout/" + simulation.orderId + "/simulate", { method: "POST", data: { outcome } });
        if (result.declined) {
            status.textContent = "Pagamento recusado. Podes tentar novamente nesta sessão.";
            status.hidden = false;
            return;
        }
        $("#payment-simulator").close();
        const paid = result.paymentStatus === 2;
        if (!paid) {
            const saved = storage.get("ecommerce-checkout", null);
            if (saved?.orderId === result.orderId) storage.set("ecommerce-checkout", null);
        }
        await loadOrders();
        await loadProducts();
        showAccount();
        notify(paid ? "Pagamento simulado aprovado. A encomenda está em preparação."
            : "Sessão expirada. A encomenda foi cancelada e o stock foi reposto.");
    } catch (error) {
        status.textContent = error.message || "Falhou a simulação de pagamento.";
        if ($("#payment-simulator").open) status.hidden = false;
        else notify(status.textContent, true);
    } finally {
        simulationBusy = false;
        buttons.forEach(button => { button.disabled = false; });
    }
}

async function signIn(credentials) {
    const authentication = await api("/api/authentication/login", { method: "POST", data: credentials });
    token = authentication.token;
    account = authentication.user;
    await fetchProfile();
    $("#login").reset();
    $("#login").hidden = $("#register").hidden = true;
    $("#logout").hidden = $("#orders").hidden = false;
    $("#account-toggle").textContent = account.firstName || account.username;
    $("#admin").hidden = $("#admin-link").hidden = account.role !== "Admin";
    $("#change-password").hidden = !configuration.localLogin;
    if (profile?.address) $("#checkout").elements.shippingAddress.value = profile.address;
    await loadOrders();
    if (account.role === "Admin") await adminPanel.open();
    notify("Sessão iniciada.");
}

function editProduct(product) {
    const form = $("#product-form");
    form.reset();
    editingProduct = product?.id;
    if (product) {
        for (const field of ["name", "categoryId", "price", "stockQuantity", "sku", "imageUrl", "description"])
            form.elements[field].value = product[field] ?? "";
        form.elements.isActive.checked = product.isActive;
        form.scrollIntoView({ block: "nearest" });
    }
    $("#active-field").hidden = $("#reset-product").hidden = !product;
    $("#product-submit").textContent = product ? "Guardar produto" : "Criar produto";
}

const adminPanel = createAdminPanel({
    api, getAccount: () => account, isLocal: () => configuration.localLogin, editProduct, refreshCatalog: loadProducts,
    node, euros, statusNames, paymentNames
});

submit("#search", async () => { search = $("#search-query").value.trim(); await loadProducts(); });
submit("#login", signIn);
submit("#change-password-form", async (data, form) => {
    await api("/api/authentication/password/change", { method: "POST", data });
    form.reset();
    $("#logout").click();
    notify("Palavra-passe alterada. Entra novamente com a nova palavra-passe.");
});
submit("#register-form", async (data, form) => {
    await api("/api/authentication/register", { method: "POST", data });
    form.reset();
    await signIn({ username: data.username, password: data.password });
});
submit("#checkout", async data => {
    if (!account) {
        showAccount();
        $("#login").elements.username.focus();
        notify("Entra na tua conta para continuar.");
        return;
    }
    const shippingAddress = data.shippingAddress.trim();
    if (!shippingAddress) throw new Error("Indica a morada de entrega.");
    if (!profile) {
        profile = await api("/api/customers/profile", { method: "POST", data: { address: shippingAddress } });
    }
    const orderItems = [...cart].map(([productId, quantity]) => ({ productId, quantity })).sort((a, b) => a.productId - b.productId);
    const order = { shippingAddress, orderItems };
    if (configuration.checkoutEnabled) {
        const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(JSON.stringify(order)));
        const fingerprint = Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, "0")).join("");
        const saved = storage.get("ecommerce-checkout", null);
        const sameCheckout = saved?.fingerprint === fingerprint && saved?.userId === account.id;
        const key = sameCheckout ? saved.key : crypto.randomUUID();
        storage.set("ecommerce-checkout", { fingerprint, key, userId: account.id, orderId: sameCheckout ? saved.orderId : null, items: [...cart] });
        const result = await api("/api/checkout", { method: "POST", data: order, key });
        if (result.paymentStatus === 1 && (result.checkoutUrl || result.simulated)) {
            storage.set("ecommerce-checkout", { fingerprint, key, userId: account.id, orderId: result.orderId, items: [...cart] });
            openCheckout(result);
            return;
        }
        if (result.paymentStatus !== 2) {
            storage.set("ecommerce-checkout", null);
            throw new Error("A sessão expirou. Podes tentar novamente.");
        }
        storage.set("ecommerce-checkout", null);
    } else {
        await api("/api/orders", { method: "POST", data: order });
    }
    cart.clear();
    rememberCart();
    await loadOrders();
    await loadProducts();
    notify("Encomenda registada.");
});
submit("#category-form", async (data, form) => {
    await api("/api/categories", { method: "POST", data });
    form.reset();
    await adminPanel.refresh();
    notify("Categoria criada.");
});
submit("#product-form", async (data, form) => {
    const path = editingProduct ? "/api/products/" + editingProduct : "/api/products";
    const product = {
        ...data, categoryId: Number(data.categoryId), price: Number(data.price), stockQuantity: Number(data.stockQuantity),
        isActive: form.elements.isActive.checked
    };
    await api(path, { method: editingProduct ? "PUT" : "POST", data: product });
    editProduct();
    await adminPanel.refresh();
    await loadProducts();
    notify("Produto guardado.");
});

$("#account-toggle").addEventListener("click", () => showAccount($("#account").hidden));
$("#cart-toggle").addEventListener("click", () => showCart($("#cart").hidden));
$("#more").addEventListener("click", () => void run(async () => { page++; await loadProducts(false); }));
$("#refresh-orders").addEventListener("click", () => void run(loadOrders));
$("#reset-product").addEventListener("click", () => editProduct());
document.querySelectorAll("#payment-simulator [data-outcome]").forEach(button =>
    button.addEventListener("click", () => void simulatePayment(button.dataset.outcome)));
$("#simulator-close").addEventListener("click", () => { $("#payment-simulator").close(); void run(loadOrders); });
$("#payment-simulator").addEventListener("cancel", event => { if (simulationBusy) event.preventDefault(); });
$("#payment-simulator").addEventListener("close", () => { simulation = null; });
$("#logout").addEventListener("click", () => {
    token = account = profile = null;
    $("#account-toggle").textContent = "Conta";
    $("#login").hidden = $("#register").hidden = false;
    $("#orders").hidden = $("#logout").hidden = $("#admin").hidden = $("#admin-link").hidden = $("#change-password").hidden = true;
    $("#checkout").reset();
    $("#order-list").replaceChildren();
    $("#change-password-form").reset();
    adminPanel.clear();
    editProduct();
    notify("Sessão terminada.");
});

void run(async () => {
    configuration = await api("/store/config");
    $("#login").hidden = $("#register").hidden = !configuration.localLogin;
    $("#account-unavailable").hidden = configuration.localLogin;
    const returnStatus = new URLSearchParams(location.search).get("checkout");
    if (returnStatus) {
        notify(returnStatus === "returned"
            ? "Regressaste do pagamento. Entra na tua conta para verificar o estado da encomenda."
            : "Regressaste à loja. Podes retomar o pagamento se a sessão ainda estiver ativa.");
        if (configuration.localLogin) showAccount();
        history.replaceState(null, "", "/");
    }
    await Promise.all([...cart.keys()].map(async id => {
        try { products.set(id, await api("/api/products/" + id)); }
        catch (error) { if (error.status === 404) cart.delete(id); else throw error; }
    }));
    rememberCart();
    await loadProducts();
});
