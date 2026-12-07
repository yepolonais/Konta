const OPERATION_TYPES = {
  Card: "Carte",
  TransferReceived: "Virement reçu",
  TransferSent: "Virement émis",
  DirectDebit: "Prélèvement",
  Loan: "Prêt",
  BankFee: "Frais bancaires"
};

const OPERATION_TYPE_ICONS = {
  Card: ["M3 6h18v12H3z", "M3 10h18", "M6 15h4"],
  TransferReceived: ["M12 4v12", "M7 11l5 5 5-5", "M5 20h14"],
  TransferSent: ["M12 16V4", "M7 9l5-5 5 5", "M5 20h14"],
  DirectDebit: ["M4 12a8 8 0 0 1 14-5", "M18 3v4h-4", "M20 12a8 8 0 0 1-14 5", "M6 21v-4h4"],
  Loan: ["M4 11l8-7 8 7", "M6 10v10h12V10", "M10 20v-5h4v5"],
  BankFee: ["M3 9l9-5 9 5", "M5 9v8", "M9 9v8", "M15 9v8", "M19 9v8", "M3 20h18"],
  Any: ["M12 5v14", "M5 8.5l14 7", "M19 8.5l-14 7"]
};

const BUDGET_GROUPS = [
  { type: "Income", label: "Revenus", emptyLabel: "Aucun poste de revenus", typeLabel: "Revenu" },
  { type: "Expense", expenseKind: "Fixed", label: "Charges fixes", emptyLabel: "Aucune charge fixe", typeLabel: "Dépense" },
  { type: "Expense", expenseKind: "Variable", label: "Dépenses variables", emptyLabel: "Aucune dépense variable", typeLabel: "Dépense" },
  { type: "Savings", label: "Épargne planifiée", emptyLabel: "Aucune épargne planifiée", typeLabel: "Épargne" }
];

const normalizeSearchText = value => value.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLocaleLowerCase("fr-FR");

const AMBIANCE_IMAGES = {
  plain: null,
  "black-mesa": "/medias/okeeffe_black-mesa-landscape-new-mexico-out-back-of-maries.jpg",
  abiquiu: "/medias/okeeffe_another-place-near-abiquiu.jpg",
  "lava-bridge": "/medias/okeeffe_black-lava-bridge-hana-coast-no-2.jpg",
  "starry-night": "/medias/Van_Gogh_Starry_Night.jpg"
};

class KontaApp extends HTMLElement {
  constructor() {
    super();
    this.attachShadow({ mode: "open" });
    this.preview = null;
    this.selectedFile = null;
    this.accountMappings = {};
    this.categories = [];
    this.accounts = [];
    this.selectedAccountId = "";
    this.legacyBudgetPending = false;
    this.annualBudgetRequestId = 0;
    this.summaryRequestId = 0;
    this.phase2RequestId = 0;
    this.accountSwitching = false;
    this.categoryRules = [];
    this.editingRuleId = null;
    this.editingCategoryId = null;
    this.transactions = [];
    this.transactionsLoaded = false;
    this.transactionsRequestId = 0;
    this.categoriesLoaded = false;
    this.transactionDetailId = null;
    this.transactionReturnPage = "transactions";
    this.transactionPage = 1;
    this.transactionFilters = { year: "", month: "", category: "" };
    this.annualBudget = null;
    this.annualBudgetCategories = [];
    this.mappingPosts = [];
    this.mappingOrphans = [];
    this.mappingMultiCategories = [];
    this.mappingTransactions = [];
    this.mappingRequestId = 0;
    this.annualBudgetMonth = null;
    this.budgetSections = [];
    this.annualBudgetSectionExpanded = new Map();
    this.monthlyRequestId = 0;
    this.editingBudgetSectionId = null;
    this.budgetSectionSaving = false;
    this.draggedBudgetPostId = null;
    this.selectedBudgetMonth = new Date().getMonth() + 1;
    this.selectedMonthlyYear = new Date().getFullYear();
    this.monthlyBudget = null;
    this.projectionRequestId = 0;
    this.importSettings = null;
    this.importSettingsSave = Promise.resolve();
    this.importSettingsErrors = {};
  }

  connectedCallback() {
    this.initializeSession();
  }

  async initializeSession() {
    this.shadowRoot.innerHTML = `<link rel="stylesheet" href="/styles.css"><main class="session-page"><p role="status">Chargement…</p></main>`;
    try {
      const configuration = await fetch("/api/session/configuration", { cache: "no-store" });
      if (!configuration.ok) throw new Error("Impossible de vérifier la configuration de connexion.");
      this.authenticationRequired = (await configuration.json()).authenticationRequired;
      if (this.authenticationRequired) {
        const response = await fetch("/api/session", { cache: "no-store" });
        if (response.status === 401) {
          this.renderLogin();
          return;
        }
        if (!response.ok) throw new Error("Impossible de vérifier la session.");
        this.sessionUser = await response.json();
        await this.refreshCsrf();
      }
      this.startApplication();
    } catch (error) {
      const status = this.shadowRoot.querySelector("[role=status]");
      status.textContent = error.message || "Impossible de démarrer Konta.";
      status.classList.add("error");
    }
  }

  async refreshCsrf() {
    const response = await fetch("/api/session/csrf", { cache: "no-store" });
    if (!response.ok) throw new Error("Impossible d'obtenir le jeton de sécurité.");
    this.csrfToken = (await response.json()).token;
  }

  renderLogin() {
    this.shadowRoot.innerHTML = `
      <link rel="stylesheet" href="/styles.css">
      <main class="session-page">
        <section class="panel session-panel" aria-labelledby="login-title">
          <div class="brand"><span class="brand-mark">K</span>Konta</div>
          <h1 id="login-title">Connexion</h1>
          <form id="login-form" class="session-form">
            <label>Identifiant<input name="userName" autocomplete="username" maxlength="256" required></label>
            <label>Mot de passe<input name="password" type="password" autocomplete="current-password" maxlength="1024" required></label>
            <p class="feedback error" id="login-feedback" role="status" aria-live="polite" hidden></p>
            <button type="submit">Se connecter</button>
          </form>
        </section>
      </main>`;
    this.shadowRoot.querySelector("#login-form").addEventListener("submit", async event => {
      event.preventDefault();
      const form = event.currentTarget;
      const button = form.querySelector("button");
      const feedback = this.shadowRoot.querySelector("#login-feedback");
      button.disabled = true;
      feedback.hidden = true;
      try {
        await this.refreshCsrf();
        const response = await fetch("/api/session/login", {
          method: "POST",
          headers: { "Content-Type": "application/json", "X-Konta-CSRF": this.csrfToken },
          body: JSON.stringify({ userName: form.elements.userName.value, password: form.elements.password.value })
        });
        if (!response.ok) throw new Error(await this.responseError(response, "Connexion impossible."));
        window.location.reload();
      } catch (error) {
        feedback.textContent = error.message;
        feedback.hidden = false;
        button.disabled = false;
      } finally {
        form.elements.password.value = "";
      }
    });
  }

  async responseError(response, fallback) {
    if (response.status === 429) return "Trop de tentatives. Réessayez plus tard.";
    const contentType = response.headers.get("content-type") || "";
    if (contentType.includes("json")) {
      const problem = await response.json();
      return problem.detail || problem.title || fallback;
    }
    return fallback;
  }

  async apiFetch(url, options = {}) {
    const headers = new Headers(options.headers);
    const method = (options.method || "GET").toUpperCase();
    if (this.authenticationRequired && !["GET", "HEAD", "OPTIONS"].includes(method)) {
      headers.set("X-Konta-CSRF", this.csrfToken);
    }
    const response = await fetch(url, { ...options, headers });
    if (this.authenticationRequired && response.status === 401) {
      window.location.reload();
      throw new Error("La session a expiré. Reconnectez-vous.");
    }
    return response;
  }

  setupSessionControls() {
    const dialog = this.shadowRoot.querySelector("#session-dialog");
    const feedback = this.shadowRoot.querySelector("#session-feedback");
    const form = this.shadowRoot.querySelector("#password-form");
    const open = this.shadowRoot.querySelector("#open-session");
    open.hidden = false;
    this.shadowRoot.querySelector("#session-name").textContent = this.sessionUser.userName;
    open.addEventListener("click", () => {
      feedback.hidden = true;
      dialog.showModal();
    });
    this.shadowRoot.querySelector("#close-session").addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => form.reset());
    form.addEventListener("submit", async event => {
      event.preventDefault();
      const button = form.querySelector("button");
      button.disabled = true;
      feedback.hidden = true;
      try {
        if (form.elements.newPassword.value !== form.elements.confirmation.value) {
          throw new Error("Les nouveaux mots de passe ne correspondent pas.");
        }
        const response = await this.apiFetch("/api/session/password", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            currentPassword: form.elements.currentPassword.value,
            newPassword: form.elements.newPassword.value
          })
        });
        if (!response.ok) throw new Error(await this.responseError(response, "Modification impossible."));
        form.reset();
        await this.refreshCsrf();
        feedback.textContent = "Mot de passe modifié.";
        feedback.classList.remove("error");
      } catch (error) {
        feedback.textContent = error.message;
        feedback.classList.add("error");
      } finally {
        feedback.hidden = false;
        button.disabled = false;
      }
    });
    this.shadowRoot.querySelector("#logout").addEventListener("click", async event => {
      event.currentTarget.disabled = true;
      try {
        const response = await this.apiFetch("/api/session/logout", { method: "POST" });
        if (!response.ok) throw new Error(await this.responseError(response, "Déconnexion impossible."));
        window.location.reload();
      } catch (error) {
        feedback.textContent = error.message;
        feedback.classList.add("error");
        feedback.hidden = false;
        event.currentTarget.disabled = false;
      }
    });
    if (this.sessionUser.isAdministrator) this.setupAdministration();
  }

  setupAdministration() {
    const dialog = this.shadowRoot.querySelector("#admin-dialog");
    const open = this.shadowRoot.querySelector("#open-admin");
    const feedback = this.shadowRoot.querySelector("#admin-feedback");
    const form = this.shadowRoot.querySelector("#admin-user-form");
    const commonForm = this.shadowRoot.querySelector("#admin-common-form");
    const status = (message, error = false) => {
      feedback.textContent = message;
      feedback.className = error ? "feedback error" : "feedback";
      feedback.hidden = !message;
    };
    const load = async () => {
      const usersResponse = await this.apiFetch("/api/users");
      if (!usersResponse.ok) throw new Error("Impossible de charger l'administration.");
      const users = await usersResponse.json();
      const administrator = users.find(user => user.id === this.sessionUser.id);
      if (!administrator) throw new Error("Impossible de trouver le compte administrateur.");
      const accounts = administrator.accountPermissions;
      const common = accounts.find(account => account.isCommon);
      this.shadowRoot.querySelector("#admin-common-status").textContent = common
        ? `Compte par défaut actuel : ${common.accountName}.`
        : "Aucun compte par défaut défini.";
      const accountSelect = commonForm.elements.accountId;
      accountSelect.replaceChildren(this.option("", "Choisir un compte"));
      for (const account of accounts.filter(item => !item.isCommon)) {
        accountSelect.append(this.option(account.accountId, account.accountName));
      }
      const list = this.shadowRoot.querySelector("#admin-users");
      list.replaceChildren();
      for (const user of users) {
        const group = document.createElement("section");
        group.className = "admin-user";
        const name = document.createElement("strong");
        name.textContent = user.userName;
        group.append(name);
        if (user.isAdministrator) {
          const role = document.createElement("span");
          role.textContent = " — Administrateur";
          group.append(role);
        } else {
          for (const account of user.accountPermissions) {
            const row = document.createElement("form");
            row.className = "admin-user-row";
            const accountName = document.createElement("strong");
            accountName.textContent = account.accountName;
            const label = document.createElement("label");
            label.textContent = "Permission";
            const select = document.createElement("select");
            select.setAttribute("aria-label", `Accès de ${user.userName} au compte ${account.accountName}`);
            select.append(this.option("None", "Aucun"), this.option("Read", "Lecture seule"),
              this.option("Write", "Lecture et écriture"));
            select.value = account.access;
            label.append(select);
            const save = document.createElement("button");
            save.type = "submit";
            save.textContent = "Enregistrer";
            row.append(accountName, label, save);
            row.addEventListener("submit", async event => {
              event.preventDefault();
              save.disabled = true;
              select.disabled = true;
              status("");
              try {
                const response = await this.apiFetch(`/api/users/${user.id}/accounts/${account.accountId}/access`, {
                  method: "PUT",
                  headers: { "Content-Type": "application/json" },
                  body: JSON.stringify({ access: select.value })
                });
                if (!response.ok) throw new Error(await this.responseError(response, "Impossible de modifier l'accès."));
                status("Permission enregistrée.");
              } catch (error) {
                status(error.message, true);
              } finally {
                save.disabled = false;
                select.disabled = false;
              }
            });
            group.append(row);
          }
        }
        list.append(group);
      }
    };
    open.hidden = false;
    open.addEventListener("click", async () => {
      status("");
      dialog.showModal();
      try {
        await load();
      } catch (error) {
        status(error.message, true);
      }
    });
    this.shadowRoot.querySelector("#close-admin").addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => form.reset());
    form.addEventListener("submit", async event => {
      event.preventDefault();
      const button = form.querySelector("button");
      button.disabled = true;
      status("");
      try {
        const response = await this.apiFetch("/api/users", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ userName: form.elements.userName.value, password: form.elements.password.value })
        });
        if (!response.ok) throw new Error(await this.responseError(response, "Impossible de créer l'utilisateur."));
        form.reset();
        await load();
        status("Utilisateur créé sans accès à vos comptes.");
      } catch (error) {
        status(error.message, true);
      } finally {
        button.disabled = false;
      }
    });
    commonForm.addEventListener("submit", async event => {
      event.preventDefault();
      const accountId = commonForm.elements.accountId.value;
      if (!accountId || !window.confirm("Changer le compte par défaut ? Les permissions de chaque compte seront conservées.")) return;
      const button = commonForm.querySelector("button");
      button.disabled = true;
      status("");
      try {
        const response = await this.apiFetch(`/api/accounts/${accountId}/common`, { method: "PUT" });
        if (!response.ok) throw new Error(await this.responseError(response, "Impossible de changer le compte par défaut."));
        window.location.reload();
      } catch (error) {
        status(error.message, true);
        button.disabled = false;
      }
    });
  }

  startApplication() {
    this.renderShell();
    this.setTheme(localStorage.getItem("konta-theme") === "dark" ? "dark" : "light");
    this.setAmbiance(localStorage.getItem("konta-ambiance") || "plain");
    this.handlePageNavigation = () => {
      this.showPage(window.location.hash.slice(1) || "budget");
    };
    window.addEventListener("hashchange", this.handlePageNavigation);
    window.addEventListener("popstate", this.handlePageNavigation);
    this.handleBudgetResize = () => {
      this.renderAnnualBudget();
    };
    window.addEventListener("resize", this.handleBudgetResize);
    this.showPage(window.location.hash.slice(1) || "budget");
    this.loadImportSettings();
    this.phase2DataPromise = this.initializeAccounts();
  }

  disconnectedCallback() {
    window.removeEventListener("hashchange", this.handlePageNavigation);
    window.removeEventListener("popstate", this.handlePageNavigation);
    window.removeEventListener("resize", this.handleBudgetResize);
  }

  renderShell() {
    this.shadowRoot.innerHTML = `
      <link rel="stylesheet" href="/styles.css">
      <div class="shell">
        <header class="topbar">
          <a class="brand" href="/" aria-label="Konta, accueil"><span class="brand-mark">K</span>Konta</a>
          <nav class="nav" aria-label="Navigation principale">
            <a class="nav-plan" href="#budget" aria-current="page"><span class="nav-plan-kicker">Prévisionnel</span>Budget</a>
            <span class="nav-separator" aria-hidden="true"></span>
            <a href="#monthly">Prévu vs réalisé</a>
            <a href="#projection">Projection</a>
            <a href="#summary">Synthèses</a>
            <a href="#transactions">Opérations</a>
            <a href="#import">Import CSV</a>
          </nav>
          <div class="appearance-controls" aria-label="Apparence">
            <button class="secondary-button session-menu-button" type="button" id="open-admin" hidden>Administration</button>
            <button class="secondary-button session-menu-button" type="button" id="open-session" hidden>Mon compte</button>
            <button class="theme-toggle" type="button" aria-label="Activer le mode sombre" aria-pressed="false">
              <span class="theme-toggle-icon" aria-hidden="true">☾</span><span class="theme-toggle-label">Sombre</span>
            </button>
          </div>
        </header>
        <dialog class="budget-dialog" id="session-dialog" aria-labelledby="session-title">
          <div class="budget-dialog-heading"><h2 id="session-title">Mon compte</h2><button type="button" class="secondary-button budget-dialog-close" id="close-session" aria-label="Fermer">×</button></div>
          <p>Connecté : <strong id="session-name"></strong></p>
          <form id="password-form" class="session-form">
            <label>Mot de passe actuel<input name="currentPassword" type="password" autocomplete="current-password" maxlength="1024" required></label>
            <label>Nouveau mot de passe<input name="newPassword" type="password" autocomplete="new-password" minlength="12" maxlength="1024" required></label>
            <label>Confirmer le nouveau mot de passe<input name="confirmation" type="password" autocomplete="new-password" minlength="12" maxlength="1024" required></label>
            <button type="submit">Changer le mot de passe</button>
          </form>
          <p class="feedback" id="session-feedback" role="status" aria-live="polite" hidden></p>
          <button type="button" class="secondary-button" id="logout">Se déconnecter</button>
        </dialog>
        <dialog class="budget-dialog admin-dialog" id="admin-dialog" aria-labelledby="admin-title">
          <div class="budget-dialog-heading"><h2 id="admin-title">Administration</h2><button type="button" class="secondary-button budget-dialog-close" id="close-admin" aria-label="Fermer">×</button></div>
          <div class="admin-content">
            <h3>Compte par défaut</h3>
            <p>Ce compte est utilisé par défaut pour les budgets. Sa désignation ne donne aucun droit d'accès.</p>
            <p id="admin-common-status" role="status"></p>
            <form id="admin-common-form" class="session-form">
              <label>Désigner un compte par défaut<select name="accountId" required></select></label>
              <button type="submit" class="secondary-button">Définir par défaut</button>
            </form>
            <h3>Utilisateurs</h3>
            <div id="admin-users"></div>
            <h3>Créer un utilisateur</h3>
            <p>Le nouvel utilisateur n'a aucun accès à vos comptes tant qu'une permission ne lui est pas accordée.</p>
            <form id="admin-user-form" class="session-form">
              <label>Identifiant<input name="userName" autocomplete="off" maxlength="256" required></label>
              <label>Mot de passe initial<input name="password" type="password" autocomplete="new-password" minlength="12" maxlength="1024" required></label>
              <button type="submit">Créer l'utilisateur</button>
            </form>
            <p class="feedback" id="admin-feedback" role="status" aria-live="polite" hidden></p>
          </div>
        </dialog>
        <div class="account-switcher" role="group" aria-label="Compte bancaire actif">
          <div id="account-buttons"></div>
          <span id="account-switcher-status" role="status"></span>
          <span id="account-access-note" role="status"></span>
        </div>
        <div class="ambiance-control">
          <select class="ambiance-select" aria-label="Ambiance">
            <option value="plain">Aucune</option>
            <option value="black-mesa">Black Mesa Landscape</option>
            <option value="abiquiu">Another Place Near Abiquiu</option>
            <option value="lava-bridge">Black Lava Bridge</option>
            <option value="starry-night">Starry Night</option>
          </select>
        </div>
        <main>
          <div class="heading">
            <div><div class="eyebrow">Espace finances · 01</div><h1>Budget</h1><p class="intro">Planifiez les revenus, dépenses et montants mis de côté sur l’année.</p></div>
            <span class="info-tip heading-action" id="mapping-action" hidden>
              <button type="button" class="secondary-button" id="open-mapping" aria-describedby="mapping-tip">Rapprochement des opérations <span class="nav-badge mapping-badge" hidden></span></button>
              <span class="info-tip-bubble" id="mapping-tip" role="tooltip">Rapproche une catégorie d'opération à un poste budgétaire</span>
            </span>
            <button type="button" class="secondary-button heading-action" id="return-monthly" hidden>← Retour à Prévu vs réalisé</button>
            <span class="info-tip heading-action" id="categorization-action" hidden>
            <button type="button" class="secondary-button" id="open-categorization" aria-describedby="categorization-tip">Catégorisation des Opérations</button>
              <span class="info-tip-bubble" id="categorization-tip" role="tooltip">catégorise automatiquement une opération via son libellé</span>
            </span>
            <button type="button" class="secondary-button heading-action" id="return-import" hidden>← Retour à Import CSV</button>
          </div>
          <div data-page="monthly" hidden>
            <div class="budget-unassigned" id="budget-unassigned" hidden></div>
          </div>
          <section class="panel annual-budget-panel" id="budget" data-page="budget" aria-label="Budget">
            <div class="panel-head annual-budget-heading">
              <div class="budget-heading-actions">
                <button type="button" id="open-annual-budget-post">Ajouter un poste</button>
                <button type="button" class="secondary-button" id="open-budget-section">Créer un groupe</button>
              </div>
              <div class="budget-year-label" role="group" aria-label="Année du budget">
                <button type="button" class="secondary-button" id="annual-budget-year-prev" aria-label="Année précédente">‹</button>
                <input id="annual-budget-year" type="number" min="1" max="9998" aria-label="Année" required>
                <button type="button" class="secondary-button" id="annual-budget-year-next" aria-label="Année suivante">›</button>
              </div>
            </div>
            <dialog class="budget-dialog" id="annual-budget-post-dialog" aria-labelledby="annual-budget-post-dialog-title">
              <div class="budget-dialog-heading"><h2 id="annual-budget-post-dialog-title">Ajouter un poste</h2><button type="button" class="secondary-button budget-dialog-close" aria-label="Fermer">×</button></div>
              <form class="annual-budget-form" id="annual-budget-form">
              <label>Nom du poste<input id="annual-budget-post-name" maxlength="100" placeholder="Ex. Loyer, salaires, vacances" required></label>
              <label>Type<select id="annual-budget-post-type">
                <option value="Income">Revenu</option>
                <option value="Expense">Dépense</option>
                <option value="Savings">Épargne planifiée</option>
              </select></label>
              <label id="annual-budget-expense-kind-field" hidden>Catégorie de dépense<select id="annual-budget-expense-kind">
                <option value="Variable">Dépense variable</option>
                <option value="Fixed">Charge fixe</option>
              </select></label>
                <p class="feedback" id="annual-budget-dialog-feedback" role="status" aria-live="polite" hidden></p>
                <button type="submit">Ajouter un poste</button>
              </form>
            </dialog>
            <dialog class="budget-dialog" id="budget-section-dialog" aria-labelledby="budget-section-dialog-title">
              <div class="budget-dialog-heading"><h2 id="budget-section-dialog-title">Créer un groupe</h2><button type="button" class="secondary-button budget-dialog-close" aria-label="Fermer">×</button></div>
              <form class="budget-section-form" id="budget-section-form">
              <label>Nom du groupe<input id="budget-section-name" maxlength="100" required></label>
              <div class="budget-section-post-picker">
                <span id="budget-section-posts-label">Postes à regrouper</span>
                <div class="budget-section-multiselect">
                  <button type="button" class="secondary-button budget-section-multiselect-trigger"
                    id="budget-section-posts-toggle" aria-labelledby="budget-section-posts-label budget-section-posts-summary"
                    aria-expanded="false" aria-controls="budget-section-post-options">
                    <span id="budget-section-posts-summary">Sélectionner des postes</span><span aria-hidden="true">▾</span>
                  </button>
                  <div class="budget-section-post-options" id="budget-section-post-options" role="group"
                    aria-label="Postes à regrouper" hidden></div>
                </div>
              </div>
                <p class="feedback" id="budget-section-dialog-feedback" role="status" aria-live="polite" hidden></p>
                <button type="submit" class="secondary-button budget-section-submit" id="budget-section-save">Créer un groupe</button>
              </form>
            </dialog>
            <p class="feedback" id="budget-section-feedback" role="status" aria-live="polite" hidden></p>
            <p class="feedback" id="annual-budget-feedback" role="status" aria-live="polite" hidden></p>
            <div class="table-wrap annual-budget-table-wrap">
              <table class="annual-budget-table">
                <thead id="annual-budget-head"></thead>
                <tbody id="annual-budget-body"></tbody>
                <tfoot id="annual-budget-foot"></tfoot>
              </table>
            </div>
            <p class="budget-section-note">* Total partiel : au moins un poste n’a pas de prévision pour la période.</p>
            <p class="empty" id="annual-budget-empty" hidden>Ajoutez vos premiers postes prévisionnels pour construire le budget de l’année.</p>
          </section>
          <section class="panel budget-monthly-panel" id="monthly" data-page="monthly" aria-label="Prévu vs réalisé" hidden>
            <section class="budget-monthly-review" aria-label="Comparatif mensuel">
              <div class="budget-monthly-heading">
                <div class="budget-monthly-filters">
                  <div class="budget-year-label" role="group" aria-label="Mois du suivi">
                    <button type="button" class="secondary-button" id="monthly-review-month-prev" aria-label="Mois précédent">‹</button>
                    <select id="monthly-review-month" aria-label="Mois"></select>
                    <button type="button" class="secondary-button" id="monthly-review-month-next" aria-label="Mois suivant">›</button>
                  </div>
                  <div class="budget-year-label" role="group" aria-label="Année du suivi">
                    <button type="button" class="secondary-button" id="monthly-review-year-prev" aria-label="Année précédente">‹</button>
                    <input id="monthly-review-year" type="number" min="1" max="9998" aria-label="Année du suivi" required>
                    <button type="button" class="secondary-button" id="monthly-review-year-next" aria-label="Année suivante">›</button>
                  </div>
                </div>
              </div>
              <p class="feedback error" id="budget-month-feedback" role="status" aria-live="polite" hidden></p>
              <div class="table-wrap">
                <table class="budget-monthly-table">
                  <thead><tr><th>Type</th><th>Poste</th><th>Prévu</th><th>Réalisé</th><th class="monthly-last-heading">Écart réalisé − prévu</th></tr></thead>
                  <tbody id="budget-monthly-body"></tbody>
                </table>
              </div>
              <p class="budget-section-note">* Total partiel : au moins un poste n’a pas de prévision pour la période.</p>
            </section>
          </section>
          <section class="panel summary-panel" id="summary" data-page="summary" aria-labelledby="summary-title">
            <div class="panel-head"><div><span class="section-kicker">Analyse financière</span><h2 id="summary-title">Vue d’ensemble</h2></div><span class="count summary-count" id="summary-count"></span></div>
            <form class="summary-filters" id="summary-form">
              <div class="summary-filter-heading"><strong>Choisir une période</strong><span>Affinez les résultats par compte ou catégorie.</span></div>
              <label>Année<input id="summary-year" type="number" min="1" max="9998" required></label>
              <label>Mois<select id="summary-month"><option value="">Année complète</option></select></label>
              <label>Compte<select id="summary-account" disabled><option value="">Sélectionnez un compte</option></select></label>
              <label>Catégorie<select id="summary-category"><option value="">Toutes les catégories</option></select></label>
              <button class="summary-submit" type="submit"><span aria-hidden="true">↻</span> Actualiser</button>
            </form>
            <p class="feedback error" id="summary-error" role="status" hidden></p>
            <div id="summary-results" hidden>
              <div class="summary-result-heading"><div><span class="section-kicker">En un coup d’œil</span><h3>Résultat de la période</h3></div><p id="summary-period"></p></div>
              <div class="summary-totals" id="summary-totals"></div>
              <div class="summary-table-heading"><div><h3>Dépenses et revenus par catégorie</h3><p>Ouvrez une catégorie pour consulter les opérations correspondantes.</p></div></div>
              <div class="table-wrap"><table class="summary-table">
                <thead><tr><th data-sort-key="name" aria-sort="none"><button type="button" class="text-button sort-button" data-sort="name" title="Trier par catégorie">Catégorie <span class="sort-caret" aria-hidden="true">⇅</span></button></th><th>Revenus</th><th>Dépenses</th><th data-sort-key="net" aria-sort="none"><button type="button" class="text-button sort-button" data-sort="net" title="Trier par solde net">Solde net <span class="sort-caret" aria-hidden="true">⇅</span></button></th><th></th></tr></thead>
                <tbody id="summary-categories"></tbody>
              </table></div>
            </div>
          </section>
          <div class="content-grid">
            <section class="panel import-source-panel" data-page="import" aria-labelledby="import-source-title">
              <div class="eyebrow">Relevé bancaire</div>
              <h2 id="import-source-title">Récupérer un relevé</h2>
              <p>Ces paramètres sont enregistrés automatiquement dans la base locale de Konta.</p>
              <div class="import-source-fields">
                <div><label for="import-bank-identifier">Mon identifiant</label><input id="import-bank-identifier" name="bankIdentifier" maxlength="100" disabled></div>
                <div><label for="import-source-url">Adresse de la banque</label>
                  <div class="import-source-controls">
                    <input id="import-source-url" name="bankUrl" type="url" maxlength="2048" required disabled>
                    <button id="import-source-go" type="button" disabled>Go</button>
                  </div>
                </div>
              </div>
              <p class="feedback" id="import-source-feedback" role="status" aria-live="polite" hidden></p>
            </section>
            <section class="panel" id="transactions" data-page="transactions" aria-labelledby="transactions-title">
              <div class="panel-head"><h2 id="transactions-title">Toutes les opérations</h2><span class="count" id="transaction-count" aria-live="polite">…</span></div>
              <form class="summary-filters" id="transactions-form">
                <div class="summary-filter-heading"><strong>Filtrer les opérations</strong><span>La période correspond à la date bancaire.</span></div>
                <label>Année<input id="transactions-year" type="number" min="1" max="9998" placeholder="Toutes les années"></label>
                <label>Mois<select id="transactions-month"><option value="">Tous les mois</option></select></label>
                <label>Catégorie<select id="transactions-category"><option value="">Toutes les catégories</option></select></label>
                <button class="summary-submit" type="submit"><span aria-hidden="true">↻</span> Actualiser</button>
              </form>
              <div class="table-wrap"><table class="transactions-table">
                <thead><tr><th>Date</th><th>Opération</th><th>Compte</th><th>Catégorie</th><th>Type</th><th style="text-align:right">Montant</th><th>Détail</th></tr></thead>
                <tbody id="transactions-body"></tbody>
              </table></div>
              <p class="empty" id="transactions-empty" hidden>Aucune opération ne correspond aux filtres.</p>
              <p class="feedback error" id="transactions-error" role="status" hidden></p>
              <div class="transactions-pagination">
                <label>Opérations par page <select id="transactions-page-size"><option>25</option><option>50</option><option>100</option></select></label>
                <span id="transactions-page-info" aria-live="polite"></span>
                <button type="button" class="secondary-button" id="transactions-prev">Précédent</button>
                <button type="button" class="secondary-button" id="transactions-next">Suivant</button>
              </div>
            </section>
            <section class="panel transaction-detail-panel" id="transaction-detail" data-page="transactions" aria-labelledby="transaction-detail-title" hidden>
              <div class="panel-head"><h2 id="transaction-detail-title">Détail de l’opération</h2><button type="button" class="secondary-button" id="transaction-return">← Retour aux opérations</button></div>
              <p class="feedback" id="transaction-detail-feedback" role="status" aria-live="polite">Chargement de l’opération…</p>
              <p class="transaction-detail-summary" id="transaction-detail-summary"></p>
              <form id="transaction-detail-form" hidden>
                <div class="transaction-detail-fields">
                  <label>Catégorie<select name="categoryId" id="transaction-detail-category"></select></label>
                  <label>Libellé personnel<input name="description" id="transaction-detail-description" maxlength="200"></label>
                  <label>Mois comptable<select name="budgetMonth" id="transaction-detail-month" required></select></label>
                  <label>Année comptable<input name="budgetYear" id="transaction-detail-year" type="number" min="1" max="9998" required></label>
                  <div class="transaction-detail-post"><span>Poste budgétaire</span><div class="transaction-detail-post-value"><strong id="transaction-detail-post"></strong><button type="button" class="secondary-button icon-button transaction-mapping" id="transaction-detail-open-mapping" title="Rapprocher l’opération" aria-label="Rapprocher l’opération" hidden></button></div></div>
                </div>
                <p class="transaction-detail-help">Le poste budgétaire est défini dans le rapprochement. Pour une catégorie multi-postes, il est choisi individuellement dans l’écran Rapprochement.</p>
                <button type="submit" id="transaction-detail-save">Enregistrer</button>
              </form>
              <div id="transaction-detail-values"></div>
            </section>
            <section class="panel import-panel" id="import" data-page="import" aria-labelledby="import-title">
              <div class="eyebrow">Relevé bancaire</div>
              <h2 id="import-title">Prévisualiser un CSV</h2>
              <p>Le fichier est analysé en mémoire. Rien n'est ajouté à la base à cette étape.</p>
              <form id="import-form">
                <label class="file-picker"><span aria-hidden="true">＋</span><span>Choisir un relevé CSV</span><input id="csv-file" name="file" type="file" accept=".csv,text/csv" required></label>
                <div class="file-name" id="file-name">Aucun fichier choisi</div>
                <button id="preview-button" type="submit">Analyser le fichier</button>
              </form>
              <p class="feedback" id="import-feedback" role="status" aria-live="polite" hidden></p>
            </section>
          </div>
          <section class="panel preview" id="preview-panel" data-page="import" aria-labelledby="preview-title" hidden>
            <div class="panel-head"><h2 id="preview-title">Aperçu du fichier</h2><span class="count" id="preview-count"></span></div>
            <p class="preview-summary" id="preview-summary"></p>
            <div class="preview-toolbar">
              <label class="preview-filter"><input id="hide-duplicates" type="checkbox" checked> Masquer les doublons détectés</label>
              <label class="preview-filter"><input id="hide-categorized" type="checkbox"> Masquer les opérations catégorisées</label>
            </div>
            <div class="table-wrap"><table class="preview-table">
              <thead><tr><th>Date</th><th>Détails</th><th>Compte Konta</th><th>Catégorie / suggestion</th><th style="text-align:right">Montant (€)</th><th>Inclure</th></tr></thead>
              <tbody id="preview-body"></tbody>
            </table></div>
            <div class="account-setup" id="account-setup" hidden></div>
            <div class="preview-actions"><button id="commit-button" type="button" disabled>Enregistrer les opérations</button></div>
            <div class="errors" id="preview-errors" hidden></div>
          </section>
          <section class="panel projection-panel" id="projection" data-page="projection" aria-label="Projection du compte" hidden>
            <div class="projection-content">
              <p id="projection-status" class="feedback" role="status" aria-live="polite"></p>
              <div id="projection-result" hidden>
                <div class="projection-totals" id="projection-totals"></div>
                <p class="projection-note">Projection indicative calculée à partir des opérations importées et du budget restant. Grille : 200 € ; repères principaux : 1 000 €.</p>
                <p id="projection-warning" class="projection-note"></p>
                <div class="projection-visual">
                  <div class="projection-chart-wrap"><svg id="projection-chart" role="img" aria-label="Évolution du solde connu et projection jusqu’à la fin du mois"></svg></div>
                  <section class="projection-expected" aria-labelledby="projection-expected-title">
                    <h3 id="projection-expected-title">Opérations attendues</h3>
                    <ul id="projection-expected-list"></ul>
                    <p id="projection-expected-empty" class="projection-note" hidden>Aucun montant restant calculé.</p>
                  </section>
                </div>
              </div>
            </div>
          </section>
          <section class="panel balance-panel" id="account-balance" data-page="import" aria-labelledby="balance-title">
            <div class="eyebrow">Après l’import</div>
            <h2 id="balance-title">Solde constaté d’un compte</h2>
            <p>Facultatif : le solde est repris automatiquement de l’en-tête des relevés CSV récents. Sinon, indiquez le solde réel de votre compte juste après une opération (par défaut, la dernière).</p>
            <form class="balance-form" id="balance-form">
              <label>Compte<select id="balance-account" required></select></label>
              <label>Opération de référence<select id="balance-transaction" required></select></label>
              <button type="button" class="secondary-button" id="balance-open-transaction" disabled>Ouvrir l’opération de référence</button>
              <label>Solde juste après l’opération (€)<input id="reference-balance" type="number" step="0.01" required></label>
              <button type="submit">Définir le solde</button>
            </form>
            <p id="balance-result" class="balance-result" role="status"></p>
            <p class="feedback" id="balance-feedback" role="status" aria-live="polite" hidden></p>
          </section>
          <div id="mapping" data-page="mapping">
            <section class="panel mapping-panel" aria-labelledby="mapping-title">
              <div class="panel-head"><h2 id="mapping-title">Rapprochement catégories / postes</h2></div>
              <p class="rules-intro">Une catégorie normale rattache automatiquement ses opérations à un poste. En mode multi-postes, chaque opération est rattachée individuellement.</p>
              <p class="feedback" id="mapping-feedback" role="status" aria-live="polite" hidden></p>
              <div class="mapping-orphans" id="mapping-orphans"></div>
              <div class="mapping-posts" id="mapping-posts"></div>
            </section>
            <div class="mapping-multi" id="mapping-multi"></div>
          </div>
          <section class="panel rules-panel" id="category-rules" data-page="category-rules" aria-labelledby="rules-title">
            <div class="panel-head">
              <div class="rules-title-group">
                <h2 id="rules-title">Associations motif → catégorie</h2>
                <span class="info-tip">
                  <button type="button" class="info-tip-button" aria-label="À propos des associations" aria-describedby="rules-info"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9"></circle><path d="M12 11v5"></path><path d="M12 8h.01"></path></svg></button>
                  <span class="info-tip-bubble" id="rules-info" role="tooltip">Une association dirige automatiquement vers une catégorie les opérations dont le détail contient un motif (commerçant d’un paiement carte, émetteur d’un virement ou d’un prélèvement…). Une association limitée à un type d’opération est prioritaire, puis le motif le plus long.</span>
                </span>
              </div>
              <span class="count" id="rules-count"></span>
            </div>
            <form class="rule-form" id="category-rule-form">
              <label>Motif à rechercher<input id="rule-pattern" name="pattern" maxlength="200" required></label>
              <label>Type d’opération<select id="rule-operation-type" name="operationType">
                <option value="">Tous les types</option>
                ${Object.entries(OPERATION_TYPES).map(([value, label]) => `<option value="${value}">${label}</option>`).join("")}
              </select></label>
              <label>Catégorie<select id="rule-category" name="categoryId" required></select></label>
              <div class="rule-form-actions"><button id="rule-submit" type="submit">Associer</button><button id="rule-cancel" type="button" class="secondary-button" hidden>Annuler</button></div>
            </form>
            <form class="category-form" id="category-form">
              <label>Nouvelle catégorie<input id="new-category-name" maxlength="100" required></label>
              <button id="category-submit" type="submit" class="secondary-button">Ajouter une catégorie</button>
              <button id="category-cancel" type="button" class="secondary-button" hidden>Annuler</button>
            </form>
            <div class="category-list" id="category-list" aria-label="Catégories actives"></div>
            <p class="feedback" id="rules-feedback" role="status" aria-live="polite" hidden></p>
          </section>
        </main>
      </div>`;

    if (this.authenticationRequired) this.setupSessionControls();
    this.shadowRoot.querySelector("#csv-file").addEventListener("change", event => {
      this.selectedFile = event.target.files[0] ?? null;
      this.shadowRoot.querySelector("#file-name").textContent = event.target.files[0]?.name ?? "Aucun fichier choisi";
    });
    for (const id of ["import-bank-identifier", "import-source-url"]) {
      const input = this.shadowRoot.querySelector(`#${id}`);
      input.addEventListener("input", () => input.setCustomValidity(""));
      input.addEventListener("blur", () => this.saveImportSettings(input));
    }
    this.shadowRoot.querySelector("#import-source-go").addEventListener("click", () => {
      const input = this.shadowRoot.querySelector("#import-source-url");
      if (!input.reportValidity()) return;

      let destination;
      try {
        destination = new URL(input.value.trim());
      } catch {
        input.setCustomValidity("Saisissez une adresse Web valide commençant par https:// ou http://.");
        input.reportValidity();
        return;
      }

      if (!["http:", "https:"].includes(destination.protocol) || destination.username || destination.password) {
        input.setCustomValidity("Utilisez une adresse Web http:// ou https:// sans identifiant.");
        input.reportValidity();
        return;
      }

      input.setCustomValidity("");
      window.open(destination.href, "_blank", "noopener,noreferrer");
    });
    this.shadowRoot.querySelector(".nav").addEventListener("click", event => {
      const link = event.target.closest("a[href^='#']");
      if (!link) return;
      event.preventDefault();
      const page = link.hash.slice(1);
      if (page === (window.location.hash.slice(1) || "transactions")) {
        this.showPage(page);
      } else {
        window.history.pushState(null, "", link.hash);
        this.showPage(page);
      }
    });
    this.shadowRoot.querySelector("#open-categorization").addEventListener("click", () => {
      window.location.hash = "category-rules";
    });
    this.shadowRoot.querySelector("#return-import").addEventListener("click", () => {
      window.location.hash = "import";
    });
    this.shadowRoot.querySelector("#open-mapping").addEventListener("click", () => {
      window.location.hash = "mapping";
    });
    this.shadowRoot.querySelector("#return-monthly").addEventListener("click", () => {
      window.location.hash = "monthly";
    });
    this.shadowRoot.querySelector("#account-buttons").addEventListener("click", event => {
      const button = event.target.closest("button[data-account-id]");
      if (button) this.selectAccount(button.dataset.accountId);
    });
    this.shadowRoot.querySelector(".theme-toggle").addEventListener("click", () => {
      this.setTheme(this.dataset.theme === "dark" ? "light" : "dark", true);
    });
    this.shadowRoot.querySelector(".ambiance-select").addEventListener("change", event => {
      this.setAmbiance(event.target.value, true);
    });
    this.shadowRoot.querySelector("#import-form").addEventListener("submit", event => this.previewFile(event));
    this.shadowRoot.querySelector("#preview-panel").addEventListener("click", event => this.handlePreviewAction(event));
    this.shadowRoot.querySelector("#summary-form").addEventListener("submit", event => {
      event.preventDefault();
      this.loadSummary();
    });
    this.shadowRoot.querySelector("#transactions-form").addEventListener("submit", event => {
      event.preventDefault();
      this.transactionFilters = {
        year: this.shadowRoot.querySelector("#transactions-year").value,
        month: this.shadowRoot.querySelector("#transactions-month").value,
        category: this.shadowRoot.querySelector("#transactions-category").value
      };
      this.transactionPage = 1;
      this.renderTransactions();
    });
    this.shadowRoot.querySelector("#transactions-page-size").addEventListener("change", () => {
      this.transactionPage = 1;
      this.renderTransactions();
    });
    this.shadowRoot.querySelector("#transactions-prev").addEventListener("click", () => {
      this.transactionPage--;
      this.renderTransactions();
    });
    this.shadowRoot.querySelector("#transactions-next").addEventListener("click", () => {
      this.transactionPage++;
      this.renderTransactions();
    });
    this.shadowRoot.querySelector("#transaction-return").addEventListener("click", () => {
      window.location.hash = this.transactionReturnPage;
    });
    const detailMapping = this.shadowRoot.querySelector("#transaction-detail-open-mapping");
    detailMapping.append(this.mappingLinkIcon());
    detailMapping.addEventListener("click", () => {
      const transaction = this.transactions.find(item => item.id.toLowerCase() === this.transactionDetailId?.toLowerCase());
      if (transaction) this.openTransactionMapping(transaction, this.shadowRoot.querySelector("#transaction-detail-feedback"), true);
    });
    this.shadowRoot.querySelector("#transaction-detail-form").addEventListener("submit", event => this.saveTransactionDetails(event));
    this.shadowRoot.querySelector("#annual-budget-form").addEventListener("submit", event => this.createAnnualBudgetPost(event));
    this.shadowRoot.querySelector("#budget-section-form").addEventListener("submit", event => this.saveBudgetSection(event));
    const postDialog = this.shadowRoot.querySelector("#annual-budget-post-dialog");
    const sectionDialog = this.shadowRoot.querySelector("#budget-section-dialog");
    this.shadowRoot.querySelector("#open-annual-budget-post").addEventListener("click", () => {
      this.shadowRoot.querySelector("#annual-budget-dialog-feedback").hidden = true;
      postDialog.showModal();
      this.shadowRoot.querySelector("#annual-budget-post-name").focus();
    });
    this.shadowRoot.querySelector("#open-budget-section").addEventListener("click", () => {
      this.editingBudgetSectionId = null;
      this.shadowRoot.querySelector("#budget-section-form").reset();
      this.setBudgetSectionFeedback("");
      this.renderBudgetSectionForm([]);
      sectionDialog.showModal();
      this.shadowRoot.querySelector("#budget-section-name").focus();
    });
    for (const dialog of [postDialog, sectionDialog]) {
      dialog.querySelector(".budget-dialog-close").addEventListener("click", () => dialog.close());
    }
    sectionDialog.addEventListener("close", () => this.closeBudgetSectionPicker());
    const sectionPicker = this.shadowRoot.querySelector("#budget-section-posts-toggle");
    const sectionOptions = this.shadowRoot.querySelector("#budget-section-post-options");
    sectionPicker.addEventListener("click", () => {
      sectionOptions.hidden = !sectionOptions.hidden;
      sectionPicker.setAttribute("aria-expanded", String(!sectionOptions.hidden));
    });
    sectionOptions.addEventListener("change", () => this.updateBudgetSectionPickerLabel());
    sectionOptions.addEventListener("keydown", event => {
      if (event.key === "Escape" && !sectionOptions.hidden) {
        event.preventDefault();
        this.closeBudgetSectionPicker();
        sectionPicker.focus();
      }
    });
    this.shadowRoot.addEventListener("click", event => {
      if (!event.target.closest(".budget-section-multiselect")) this.closeBudgetSectionPicker();
    });
    this.shadowRoot.querySelector("#annual-budget-post-type").addEventListener("change", event => {
      this.shadowRoot.querySelector("#annual-budget-expense-kind-field").hidden = event.target.value !== "Expense";
    });
    this.shadowRoot.querySelector("#annual-budget-year").addEventListener("change", () => this.loadAnnualBudget());
    for (const [selector, step] of [["#annual-budget-year-prev", -1], ["#annual-budget-year-next", 1]]) {
      this.shadowRoot.querySelector(selector).addEventListener("click", () => {
        const input = this.shadowRoot.querySelector("#annual-budget-year");
        const year = Number(input.value) + step;
        if (year < 1 || year > 9998) return;
        input.value = year;
        this.loadAnnualBudget();
      });
    }
    this.shadowRoot.querySelector("#monthly-review-month").addEventListener("change", event => {
      this.selectedBudgetMonth = Number(event.target.value);
      this.renderAnnualBudget();
      this.loadAnnualBudgetMonth();
    });
    const monthlyYearInput = this.shadowRoot.querySelector("#monthly-review-year");
    const changeMonthlyYear = year => {
      if (!Number.isInteger(year) || year < 1 || year > 9998) {
        monthlyYearInput.value = this.selectedMonthlyYear;
        return;
      }
      this.selectedMonthlyYear = year;
      monthlyYearInput.value = year;
      this.loadAnnualBudgetMonth();
    };
    monthlyYearInput.addEventListener("change", () => changeMonthlyYear(Number(monthlyYearInput.value)));
    for (const [selector, step] of [["#monthly-review-year-prev", -1], ["#monthly-review-year-next", 1]]) {
      this.shadowRoot.querySelector(selector).addEventListener("click", () => changeMonthlyYear(this.selectedMonthlyYear + step));
    }
    for (const [selector, step] of [["#monthly-review-month-prev", -1], ["#monthly-review-month-next", 1]]) {
      this.shadowRoot.querySelector(selector).addEventListener("click", () => {
        let month = this.selectedBudgetMonth + step;
        let targetYear = this.selectedMonthlyYear;
        if (month < 1) { month = 12; targetYear--; }
        if (month > 12) { month = 1; targetYear++; }
        if (targetYear < 1 || targetYear > 9998) return;
        this.selectedBudgetMonth = month;
        this.shadowRoot.querySelector("#monthly-review-month").value = String(month);
        if (targetYear !== this.selectedMonthlyYear) {
          changeMonthlyYear(targetYear);
        } else {
          this.renderAnnualBudget();
          this.loadAnnualBudgetMonth();
        }
      });
    }
    this.shadowRoot.querySelector("#budget-monthly-body").addEventListener("change", event => this.handleAnnualBudgetChange(event));
    this.shadowRoot.querySelector("#annual-budget-body").addEventListener("change", event => this.handleAnnualBudgetChange(event));
    this.shadowRoot.querySelector("#annual-budget-body").addEventListener("click", event => this.handleBudgetSectionAction(event));
    this.shadowRoot.querySelector("#annual-budget-body").addEventListener("focusin", event => {
      const input = event.target.closest("[data-month-amount]");
      if (input) input.closest("[data-post-id]").dataset.sourceMonth = input.dataset.month;
    });
    const annualBudgetBody = this.shadowRoot.querySelector("#annual-budget-body");
    annualBudgetBody.addEventListener("dragstart", event => this.handleBudgetPostDragStart(event));
    annualBudgetBody.addEventListener("dragover", event => this.handleBudgetPostDragOver(event));
    annualBudgetBody.addEventListener("dragleave", event => this.handleBudgetPostDragLeave(event));
    annualBudgetBody.addEventListener("drop", event => this.handleBudgetPostDrop(event));
    annualBudgetBody.addEventListener("dragend", () => this.clearBudgetPostDragState());
    annualBudgetBody.addEventListener("keydown", event => this.handleBudgetPostMoveKeydown(event));
    // Garde le focus sur le champ pour que la flèche reste visible et que la valeur saisie soit recopiée.
    this.shadowRoot.querySelector("#annual-budget-body").addEventListener("mousedown", event => {
      if (event.target.closest(".budget-inline-copy")) event.preventDefault();
    });
    this.shadowRoot.querySelector("#annual-budget-body").addEventListener("click", event => this.handleAnnualBudgetAction(event));
    this.shadowRoot.querySelector("#category-rule-form").addEventListener("submit", event => this.saveCategoryRule(event));
    this.shadowRoot.querySelector("#rule-cancel").addEventListener("click", () => this.resetRuleForm());
    this.shadowRoot.querySelector("#category-form").addEventListener("submit", event => this.createCategory(event));
    this.shadowRoot.querySelector("#category-cancel").addEventListener("click", () => this.resetCategoryForm());
    this.shadowRoot.querySelector("#mapping").addEventListener("click", event => this.handleMappingClick(event));
    this.shadowRoot.querySelector("#mapping").addEventListener("submit", event => this.saveMultiPostTransaction(event));
    this.shadowRoot.querySelector("#category-list").addEventListener("click", event => {
      this.handleRuleAction(event);
      this.handleCategoryAction(event);
    });
    this.shadowRoot.querySelector(".summary-table thead").addEventListener("click", event => {
      const button = event.target.closest("[data-sort]");
      if (!button) return;
      const key = button.dataset.sort;
      const current = this.summarySort?.key === key ? this.summarySort.direction : null;
      this.summarySort = { asc: { key, direction: "desc" }, desc: null }[current] ?? { key, direction: "asc" };
      if (this.summary) this.renderSummary(this.summary);
    });
    this.shadowRoot.querySelector("#balance-form").addEventListener("submit", event => this.setBalanceReference(event));
    this.shadowRoot.querySelector("#balance-account").addEventListener("change", () => {
      this.renderBalanceTransactions(true);
      this.loadBalance();
    });
    this.shadowRoot.querySelector("#balance-transaction").addEventListener("change", event => {
      this.shadowRoot.querySelector("#balance-open-transaction").disabled = !event.target.value;
    });
    this.shadowRoot.querySelector("#balance-open-transaction").addEventListener("click", () => {
      this.openTransaction(this.shadowRoot.querySelector("#balance-transaction").value);
    });
    this.shadowRoot.querySelector("#preview-body").addEventListener("change", event => {
      if (event.target.matches("[data-category]")) {
        this.updateReviewCategory(event.target);
        this.syncMatchingReviewRows(event.target.closest("tr"));
        this.refreshPendingCategoryOptions();
      }
      if (event.target.matches("[data-remember-rule], [data-rule-pattern]")) {
        this.syncMatchingReviewRows(event.target.closest("tr"));
      }
      if (event.target.matches("[data-new-category]")) {
        this.syncMatchingReviewRows(event.target.closest("tr"));
        this.refreshPendingCategoryOptions();
      }
      if (event.target.matches("[data-new-category]")) {
        setTimeout(() => this.updatePreviewVisibility(), 0);
      } else if (event.target.matches("[data-category], [data-remember-rule], [data-rule-pattern]")) {
        this.updatePreviewVisibility();
      }
    });
    this.shadowRoot.querySelector("#preview-body").addEventListener("input", event => {
      if (event.target.matches("[data-amount]")) this.updateReviewAmount(event.target);
    });
    this.shadowRoot.querySelector("#preview-body").addEventListener("focusout", event => {
      const row = event.target.closest("tr");
      if (row && !row.contains(event.relatedTarget)) {
        setTimeout(() => this.updatePreviewVisibility(), 0);
      }
    });
    this.shadowRoot.querySelector("#hide-duplicates").addEventListener("change", () => this.updatePreviewVisibility());
    this.shadowRoot.querySelector("#hide-categorized").addEventListener("change", () => this.updatePreviewVisibility());

    const year = this.shadowRoot.querySelector("#summary-year");
    year.value = new Date().getFullYear();
    const annualYear = this.shadowRoot.querySelector("#annual-budget-year");
    annualYear.value = year.value;
    this.shadowRoot.querySelector("#monthly-review-year").value = this.selectedMonthlyYear;
    const month = this.shadowRoot.querySelector("#summary-month");
    const transactionsMonth = this.shadowRoot.querySelector("#transactions-month");
    const monthlyMonth = this.shadowRoot.querySelector("#monthly-review-month");
    const detailMonth = this.shadowRoot.querySelector("#transaction-detail-month");
    for (let value = 1; value <= 12; value++) {
      const option = document.createElement("option");
      option.value = value;
      const monthName = new Intl.DateTimeFormat("fr-FR", { month: "long" }).format(new Date(2026, value - 1, 1));
      option.textContent = monthName;
      month.append(option.cloneNode(true));
      transactionsMonth.append(option.cloneNode(true));
      detailMonth.append(option.cloneNode(true));
      monthlyMonth.append(option);
    }
    monthlyMonth.value = String(this.selectedBudgetMonth);
  }

  showPage(page) {
    const detailMatch = /^transactions\/([0-9a-f-]+)$/i.exec(page);
    this.transactionDetailId = detailMatch?.[1] ?? null;
    if (detailMatch) page = "transactions";
    const pages = {
      budget: ["Budget", "Planifiez les revenus, dépenses et montants mis de côté sur l’année."],
      monthly: ["Prévu vs réalisé", "Comparez le prévu et le réalisé du mois."],
      projection: ["Projection", "Visualisez le solde du compte sélectionné et son évolution estimée jusqu’à la fin du mois."],
      transactions: ["Opérations", "Consultez les mouvements enregistrés sur vos comptes."],
      summary: ["Synthèses", "Comparez les revenus et les dépenses par mois ou par année."],
      import: ["Import CSV", "Prévisualisez, vérifiez et confirmez l’import de vos relevés."],
      mapping: ["Rapprochement", "Rattachez les catégories réelles aux postes budgétaires."],
      "category-rules": ["Catégorisation", "Gérez vos catégories et associez-leur des motifs pour classer automatiquement les opérations."]
    };
    if (!Object.hasOwn(pages, page)) page = "budget";
    const refreshTransactions = page === "transactions" && this.currentPage && this.currentPage !== page;
    this.currentPage = page;
    if (refreshTransactions) this.loadTransactions();
    this.shadowRoot.querySelector("main").dataset.currentPage = page;
    for (const element of this.shadowRoot.querySelectorAll("[data-page]")) {
      element.hidden = element.dataset.page !== page || (element.id === "preview-panel" && !this.preview);
    }

    const contentGrid = this.shadowRoot.querySelector(".content-grid");
    contentGrid.hidden = page !== "transactions" && page !== "import";
    contentGrid.classList.add("single-page");
    this.shadowRoot.querySelector("#transactions").hidden = page !== "transactions" || Boolean(this.transactionDetailId);
    this.shadowRoot.querySelector("#transaction-detail").hidden = page !== "transactions" || !this.transactionDetailId;
    this.shadowRoot.querySelector("#import").hidden = page !== "import";
    this.shadowRoot.querySelector("#preview-panel").hidden = page !== "import" || !this.preview;

    const [title, description] = pages[page];
    this.shadowRoot.querySelector(".heading h1").textContent = title;
    this.shadowRoot.querySelector(".heading .intro").textContent = description;
    this.shadowRoot.querySelector("#mapping-action").hidden = page !== "monthly";
    this.shadowRoot.querySelector("#return-monthly").hidden = page !== "mapping";
    this.shadowRoot.querySelector("#categorization-action").hidden = page !== "import";
    this.shadowRoot.querySelector("#return-import").hidden = page !== "category-rules";
    const activePage = page === "category-rules" ? "import" : page === "mapping" ? "monthly" : page;
    for (const link of this.shadowRoot.querySelectorAll(".nav a")) {
      if (link.hash === `#${activePage}`) {
        link.setAttribute("aria-current", "page");
      } else {
        link.removeAttribute("aria-current");
      }
    }
    if (this.transactionDetailId) this.renderTransactionDetail();
    if (page === "projection") this.loadProjection();
    window.scrollTo(0, 0);
  }

  setTheme(theme, persist = false) {
    this.dataset.theme = theme;
    document.documentElement.dataset.theme = theme;
    const isDark = theme === "dark";
    const toggle = this.shadowRoot.querySelector(".theme-toggle");
    toggle.setAttribute("aria-label", `Activer le mode ${isDark ? "clair" : "sombre"}`);
    toggle.setAttribute("aria-pressed", String(isDark));
    toggle.querySelector(".theme-toggle-icon").textContent = isDark ? "☀" : "☾";
    toggle.querySelector(".theme-toggle-label").textContent = isDark ? "Clair" : "Sombre";
    document.querySelector('meta[name="theme-color"]').content = isDark ? "#171416" : "#f4f5f1";
    if (persist) localStorage.setItem("konta-theme", theme);
  }

  setAmbiance(ambiance, persist = false) {
    const selectedAmbiance = Object.hasOwn(AMBIANCE_IMAGES, ambiance) ? ambiance : "plain";
    const imageUrl = AMBIANCE_IMAGES[selectedAmbiance];
    this.dataset.ambiance = selectedAmbiance;
    this.shadowRoot.querySelector(".ambiance-select").value = selectedAmbiance;
    if (imageUrl) {
      this.style.setProperty("--ambiance-image", `url("${imageUrl}")`);
    } else {
      this.style.removeProperty("--ambiance-image");
    }
    if (persist) localStorage.setItem("konta-ambiance", selectedAmbiance);
  }

  fetchForAccount(url, options = {}) {
    if (!this.selectedAccountId) throw new Error("Sélectionnez d'abord un compte bancaire.");
    const headers = new Headers(options.headers);
    headers.set("X-Konta-Account", this.selectedAccountId);
    return this.apiFetch(url, { ...options, headers });
  }

  fetchCategories() {
    return this.selectedAccountId ? this.fetchForAccount("/api/categories") : this.apiFetch("/api/categories");
  }

  async initializeAccounts() {
    const status = this.shadowRoot.querySelector("#account-switcher-status");
    try {
      const [accountsResponse, pendingResponse] = await Promise.all([
        this.apiFetch("/api/accounts"),
        this.authenticationRequired ? Promise.resolve(null) : this.apiFetch("/api/accounts/legacy-budget")
      ]);
      if (!accountsResponse.ok || (pendingResponse && !pendingResponse.ok)) throw new Error("Impossible de charger les comptes.");
      this.accounts = await accountsResponse.json();
      this.legacyBudgetPending = pendingResponse ? await pendingResponse.json() : false;
      this.renderAccountButtons();
      if (this.legacyBudgetPending) {
        status.textContent = "Sélectionnez le compte auquel rattacher le budget existant.";
      } else {
        const saved = localStorage.getItem("konta-selected-account");
        const account = this.accounts.find(item => item.isActive && item.id === saved)
          ?? this.accounts.find(item => item.isActive && item.isCommon)
          ?? this.accounts.find(item => item.isActive);
        if (account) this.selectedAccountId = account.id;
        this.renderAccountButtons();
        status.textContent = account ? "" : "Ajoutez un compte depuis l'import CSV.";
      }
      await this.loadPhase2Data();
      await Promise.all([
        this.loadAnnualBudget(),
        this.loadTransactions(),
        ...(this.currentPage === "projection" ? [this.loadProjection()] : [])
      ]);
    } catch (exception) {
      status.textContent = exception.message;
    }
  }

  renderAccountButtons() {
    const container = this.shadowRoot.querySelector("#account-buttons");
    container.replaceChildren();
    for (const account of this.accounts.filter(item => item.isActive)) {
      const button = document.createElement("button");
      button.type = "button";
      button.dataset.accountId = account.id;
      button.textContent = account.name;
      button.disabled = this.accountSwitching;
      button.setAttribute("aria-pressed", String(account.id === this.selectedAccountId));
      container.append(button);
    }
    this.updatePermissionControls();
  }

  canWriteAccount(id) {
    return !this.authenticationRequired || this.accounts.some(account => account.id === id && account.canWrite);
  }

  updatePermissionControls() {
    const canWrite = this.canWriteAccount(this.selectedAccountId);
    const canEditShared = !this.authenticationRequired || this.accounts.some(account => account.canWrite);
    for (const selector of ["#open-annual-budget-post", "#open-budget-section"]) {
      this.shadowRoot.querySelector(selector).disabled = !canWrite;
    }
    for (const selector of ["#category-rule-form", "#category-form"]) {
      this.shadowRoot.querySelector(selector).querySelectorAll("input, select, button")
        .forEach(control => { control.disabled = !canEditShared; });
    }
    const note = this.shadowRoot.querySelector("#account-access-note");
    note.textContent = this.selectedAccountId && !canWrite ? "Compte en lecture seule." : "";
  }

  async selectAccount(id) {
    const account = this.accounts.find(item => item.id === id && item.isActive);
    if (!account || this.accountSwitching || (id === this.selectedAccountId && !this.legacyBudgetPending)) return;
    const status = this.shadowRoot.querySelector("#account-switcher-status");
    if (this.legacyBudgetPending) {
      if (!window.confirm(`Rattacher le budget existant au compte « ${account.name} » ?`)) return;
      this.accountSwitching = true;
      this.renderAccountButtons();
      try {
        const response = await this.apiFetch(`/api/accounts/${id}/legacy-budget`, { method: "POST" });
        if (!response.ok) {
          const error = await response.json();
          throw new Error(error.detail ?? "Impossible de rattacher le budget.");
        }
        this.legacyBudgetPending = false;
      } catch (exception) {
        status.textContent = exception.message;
        return;
      } finally {
        this.accountSwitching = false;
        this.renderAccountButtons();
      }
    }
    this.selectedAccountId = id;
    localStorage.setItem("konta-selected-account", id);
    this.annualBudget = null;
    this.annualBudgetMonth = null;
    this.monthlyBudget = null;
    this.mappingPosts = [];
    this.mappingOrphans = [];
    this.mappingMultiCategories = [];
    this.mappingTransactions = [];
    if (this.transactionDetailId) {
      window.history.replaceState(null, "", "#transactions");
      this.showPage("transactions");
    }
    this.transactionDetailId = null;
    this.transactionPage = 1;
    ++this.annualBudgetRequestId;
    ++this.monthlyRequestId;
    ++this.mappingRequestId;
    ++this.projectionRequestId;
    ++this.summaryRequestId;
    this.budgetSections = [];
    this.editingBudgetSectionId = null;
    for (const selector of ["#annual-budget-head", "#annual-budget-body", "#annual-budget-foot",
      "#budget-monthly-body", "#budget-unassigned",
      "#mapping-orphans", "#mapping-posts", "#mapping-multi"]) {
      this.shadowRoot.querySelector(selector)?.replaceChildren();
    }
    this.renderTransactions();
    this.shadowRoot.querySelector("#summary-results").hidden = true;
    this.shadowRoot.querySelector("#projection-result").hidden = true;
    this.renderAccountButtons();
    status.textContent = "";
    this.shadowRoot.querySelector("#summary-account").value = id;
    await Promise.all([this.loadAnnualBudget(), this.loadPhase2Data(), this.loadTransactions(), this.loadProjection()]);
  }

  async loadAnnualBudget() {
    const yearInput = this.shadowRoot.querySelector("#annual-budget-year");
    const year = Number(yearInput.value);
    if (!Number.isInteger(year) || year < 1 || year > 9998) {
      this.setAnnualBudgetFeedback("Saisissez une année valide comprise entre 1 et 9998.", true);
      return;
    }

    const requestId = ++this.annualBudgetRequestId;
    this.setAnnualBudgetFeedback("Chargement du budget…");
    try {
      const [budgetResponse, categoriesResponse, sectionsResponse] = await Promise.all([
        this.fetchForAccount(`/api/annual-budgets/${year}`),
        this.fetchCategories(),
        this.fetchForAccount("/api/budget-sections")
      ]);
      const [budget, categories, sections] = await Promise.all([
        budgetResponse.json(),
        categoriesResponse.json(),
        sectionsResponse.json()
      ]);
      if (!budgetResponse.ok) throw new Error(budget.detail ?? budget.title ?? "Impossible de charger le budget.");
      if (!categoriesResponse.ok) throw new Error(categories.detail ?? categories.title ?? "Impossible de charger les catégories.");
      if (!sectionsResponse.ok) throw new Error(sections.detail ?? sections.title ?? "Impossible de charger les sections du budget.");
      if (requestId !== this.annualBudgetRequestId) return;
      this.annualBudget = budget;
      this.annualBudgetCategories = categories.filter(category => category.isActive);
      this.budgetSections = sections;
      this.renderAnnualBudget();
      this.setAnnualBudgetFeedback("");
      await this.loadAnnualBudgetMonth();
    } catch (exception) {
      if (requestId !== this.annualBudgetRequestId) return;
      this.setAnnualBudgetFeedback(exception.message, true);
    }
  }

  async loadProjection() {
    const requestId = ++this.projectionRequestId;
    const status = this.shadowRoot.querySelector("#projection-status");
    const result = this.shadowRoot.querySelector("#projection-result");
    status.textContent = "Chargement de la projection…";
    status.hidden = false;
    status.classList.remove("error");
    result.hidden = true;
    try {
      const accountsResponse = await this.apiFetch("/api/accounts");
      if (!accountsResponse.ok) throw new Error("Impossible de charger les comptes.");
      const accounts = await accountsResponse.json();
      if (requestId !== this.projectionRequestId) return;
      this.accounts = accounts;
      const selected = accounts.find(account => account.id === this.selectedAccountId);
      if (!selected) {
        status.textContent = accounts.length
          ? "Sélectionnez un compte pour afficher sa projection."
          : "Importez ou créez d’abord un compte.";
        return;
      }
      const response = await this.fetchForAccount("/api/projection");
      if (!response.ok) throw new Error("Impossible de charger la projection.");
      const projection = await response.json();
      if (requestId !== this.projectionRequestId) return;
      if (projection.currentBalance === null) {
        status.textContent = "Aucun solde de référence pour ce compte. Importez un relevé avec solde ou définissez-le dans Import CSV.";
        return;
      }
      status.textContent = "";
      status.hidden = true;
      this.renderProjection(projection);
      result.hidden = false;
    } catch (exception) {
      if (requestId !== this.projectionRequestId) return;
      status.textContent = exception.message;
      status.classList.add("error");
    }
  }

  renderProjection(projection) {
    const totals = this.shadowRoot.querySelector("#projection-totals");
    totals.replaceChildren();
    for (const [label, amount] of [["Solde actuel", projection.currentBalance], ["Solde prévisionnel", projection.projectedBalance]]) {
      const card = document.createElement("div");
      const title = document.createElement("span");
      const value = document.createElement("strong");
      title.textContent = label;
      value.textContent = this.formatCurrency(amount);
      card.append(title, value);
      totals.append(card);
    }
    const warnings = ["Historique et solde reconstitués à partir des opérations importées : un relevé incomplet peut fausser les montants."];
    if (projection.unassignedTransactionCount) warnings.push(`${projection.unassignedTransactionCount} opération(s) à rapprocher.`);
    if (projection.unmappedPostCount) warnings.push(`${projection.unmappedPostCount} poste(s) prévu(s) sans rapprochement : leur réalisé est considéré comme nul.`);
    if (projection.unplannedPostCount) warnings.push(`${projection.unplannedPostCount} poste(s) sans prévision ce mois-ci : aucun montant restant ne peut être calculé pour ces postes.`);
    this.shadowRoot.querySelector("#projection-warning").textContent = warnings.join(" ");

    const svg = this.shadowRoot.querySelector("#projection-chart");
    svg.replaceChildren();
    const add = (name, attributes, text, parent = svg) => {
      const node = document.createElementNS("http://www.w3.org/2000/svg", name);
      for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, String(value));
      if (text !== undefined) node.textContent = text;
      parent.append(node);
      return node;
    };
    const [year, month, day] = projection.today.split("-").map(Number);
    const days = new Date(year, month, 0).getDate();
    const x = value => 50 + (value - 1) * 745 / (days - 1);
    const values = [0, ...projection.history.map(point => point.balance), projection.currentBalance, projection.projectedBalance];
    const min = Math.floor(Math.min(...values) / 200) * 200 - 200;
    const max = Math.ceil(Math.max(...values) / 200) * 200 + 200;
    const plotHeight = Math.max(600, Math.min(3000, (max - min) / 200 * 18));
    const bottom = 30 + plotHeight;
    const y = value => bottom - (value - min) * plotHeight / (max - min);
    svg.setAttribute("viewBox", `0 0 820 ${bottom + 80}`);

    const defs = add("defs", {});
    for (const [id, step, className] of [["projection-minor-grid", 200, "projection-grid minor"], ["projection-major-grid", 1000, "projection-grid major"]]) {
      const height = plotHeight * step / (max - min);
      const pattern = add("pattern", { id, x: 0, y: y(0), width: 820, height, patternUnits: "userSpaceOnUse" }, undefined, defs);
      add("line", { x1: 50, x2: 795, y1: 0, y2: 0, class: className }, undefined, pattern);
      add("rect", { x: 50, y: 30, width: 745, height: plotHeight, fill: `url(#${id})` });
    }
    const labelStep = Math.ceil(28 / (plotHeight * 1000 / (max - min))) * 1000;
    for (let value = Math.ceil(min / labelStep) * labelStep; value <= max; value += labelStep) {
      if (value !== 0) add("text", { x: 43, y: y(value) + 4, "text-anchor": "end", class: "projection-axis" }, `${value / 1000}k`);
    }
    add("line", { x1: 50, x2: 795, y1: y(0), y2: y(0), class: "projection-zero" });
    add("text", { x: 43, y: y(0) + 4, "text-anchor": "end", class: "projection-axis" }, "0");
    for (const tick of [...new Set([1, 5, 10, 15, 20, 25, days].filter(value => value <= days))]) {
      add("text", { x: x(tick), y: bottom + 25, "text-anchor": "middle", class: "projection-axis" }, String(tick));
    }
    add("text", { x: 422, y: bottom + 55, "text-anchor": "middle", class: "projection-axis" }, "Jours du mois");
    const points = projection.history.map(point => `${x(Number(point.date.slice(-2)))},${y(point.balance)}`).join(" ");
    add("polyline", { points, class: "projection-history" });
    for (const point of projection.history) {
      if (point.date === projection.today && point.balance === projection.currentBalance) continue;
      const label = `${this.formatDate(point.date)} : ${this.formatCurrency(point.balance)}`;
      const marker = add("circle", { cx: x(Number(point.date.slice(-2))), cy: y(point.balance), r: 3, class: "projection-history-point", tabindex: "0", "aria-label": label });
      add("title", {}, label, marker);
    }
    add("line", { x1: x(day), y1: y(projection.currentBalance), x2: x(days), y2: y(projection.projectedBalance), class: "projection-forecast" });
    const currentLabel = `${this.formatDate(projection.today)} : ${this.formatCurrency(projection.currentBalance)}`;
    const current = add("circle", { cx: x(day), cy: y(projection.currentBalance), r: 5, class: "projection-current", tabindex: "0", "aria-label": currentLabel });
    add("title", {}, currentLabel, current);
    add("text", { x: 790, y: y(projection.projectedBalance) - 8, "text-anchor": "end", class: "projection-end" }, this.formatCurrency(projection.projectedBalance));
    const expected = this.shadowRoot.querySelector("#projection-expected-list");
    expected.replaceChildren();
    this.shadowRoot.querySelector("#projection-expected-empty").hidden = projection.bands.length > 0;
    for (const band of projection.bands) {
      const type = band.type === "Income" ? "Revenu" : band.type === "Savings" ? "Épargne" : "Dépense";
      const amountText = `${band.type === "Income" ? "+" : "−"} ${this.formatCurrency(band.amount)}`;
      const colorClass = band.type === "Income" ? "income" : band.type === "Savings" ? "savings" : "expense";
      const item = document.createElement("li");
      item.className = colorClass;
      const itemName = document.createElement("span");
      itemName.textContent = band.name;
      const itemAmount = document.createElement("strong");
      itemAmount.textContent = amountText;
      const itemType = document.createElement("span");
      itemType.className = "projection-visually-hidden";
      itemType.textContent = ` (${type})`;
      item.append(itemName, itemType, itemAmount);
      expected.append(item);
    }
  }

  async loadAnnualBudgetMonth() {
    const feedback = this.shadowRoot.querySelector("#budget-month-feedback");
    const year = this.selectedMonthlyYear;
    const month = this.selectedBudgetMonth;
    const requestId = ++this.monthlyRequestId;
    feedback.hidden = true;
    try {
      const [response, budgetResponse, sectionsResponse] = await Promise.all([
        this.fetchForAccount(`/api/annual-budgets/${year}/months/${month}`),
        this.fetchForAccount(`/api/annual-budgets/${year}`),
        this.fetchForAccount("/api/budget-sections")
      ]);
      const [result, budget, sections] = await Promise.all([response.json(), budgetResponse.json(), sectionsResponse.json()]);
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible de charger le suivi mensuel.");
      if (!budgetResponse.ok) throw new Error(budget.detail ?? budget.title ?? "Impossible de charger le budget du suivi mensuel.");
      if (!sectionsResponse.ok) throw new Error(sections.detail ?? sections.title ?? "Impossible de charger les sections personnalisées.");
      if (requestId !== this.monthlyRequestId || year !== this.selectedMonthlyYear || month !== this.selectedBudgetMonth) return;
      this.annualBudgetMonth = result;
      this.monthlyBudget = budget;
      this.budgetSections = sections;
      this.renderBudgetSectionForm();
      this.renderAnnualBudgetMonth();
    } catch (exception) {
      if (requestId !== this.monthlyRequestId) return;
      feedback.textContent = exception.message;
      feedback.hidden = false;
    }
  }

  renderBudgetSectionForm(postIds = null) {
    const form = this.shadowRoot.querySelector("#budget-section-form");
    const nameInput = this.shadowRoot.querySelector("#budget-section-name");
    const postOptions = this.shadowRoot.querySelector("#budget-section-post-options");
    const section = this.budgetSections.find(item => item.id === this.editingBudgetSectionId);
    const selectedPostIds = new Set(postIds ?? [...postOptions.querySelectorAll('input[type="checkbox"]:checked')]
      .map(input => input.value));
    const otherSections = new Map(this.budgetSections
      .filter(item => item.id !== section?.id)
      .flatMap(item => item.postIds.map(postId => [postId, item.name])));
    const posts = (this.annualBudget?.posts ?? []).filter(post =>
      (post.isActive && (post.type === "Income" || post.type === "Expense")) || selectedPostIds.has(post.id));

    this.shadowRoot.querySelector("#budget-section-save").textContent =
      section ? "Enregistrer le groupe" : "Créer un groupe";
    this.shadowRoot.querySelector("#budget-section-dialog-title").textContent =
      section ? "Modifier le groupe" : "Créer un groupe";
    postOptions.replaceChildren();
    for (const [type, label] of [["Income", "Revenus"], ["Expense", "Dépenses"], ["Savings", "Épargne déjà sélectionnée"]]) {
      const group = posts.filter(post => post.type === type);
      if (type === "Expense") group.sort((first, second) => first.name.localeCompare(second.name, "fr", { sensitivity: "base" }));
      if (!group.length) continue;
      const heading = document.createElement("strong");
      heading.textContent = label;
      postOptions.append(heading);
      for (const post of group) {
        const labelElement = document.createElement("label");
        labelElement.className = "budget-section-post-option";
        const checkbox = document.createElement("input");
        checkbox.type = "checkbox";
        checkbox.value = post.id;
        checkbox.checked = selectedPostIds.has(post.id);
        checkbox.disabled = otherSections.has(post.id);
        const text = document.createElement("span");
        text.textContent = `${post.name}${post.isActive ? "" : " (désactivé)"}${otherSections.has(post.id) ? ` · Déjà dans ${otherSections.get(post.id)}` : ""}`;
        labelElement.append(checkbox, text);
        postOptions.append(labelElement);
      }
    }
    if (!posts.length) {
      const empty = document.createElement("p");
      empty.textContent = "Aucun poste de revenu ou de dépense disponible.";
      postOptions.append(empty);
    }
    this.closeBudgetSectionPicker();
    this.updateBudgetSectionPickerLabel();
    form.querySelectorAll("input, select, button").forEach(control => { control.disabled = this.budgetSectionSaving; });
  }

  updateBudgetSectionPickerLabel() {
    const selected = [...this.shadowRoot.querySelectorAll('#budget-section-post-options input[type="checkbox"]:checked')]
      .map(input => input.nextElementSibling.textContent);
    const summary = this.shadowRoot.querySelector("#budget-section-posts-summary");
    summary.textContent = selected.length === 0 ? "Sélectionner des postes"
      : selected.length <= 2 ? selected.join(", ")
        : `${selected.length} postes sélectionnés`;
  }

  closeBudgetSectionPicker() {
    const options = this.shadowRoot.querySelector("#budget-section-post-options");
    options.hidden = true;
    this.shadowRoot.querySelector("#budget-section-posts-toggle").setAttribute("aria-expanded", "false");
  }

  async saveBudgetSection(event) {
    event.preventDefault();
    if (this.budgetSectionSaving) return;
    const form = event.currentTarget;
    const feedback = this.shadowRoot.querySelector("#budget-section-feedback");
    const id = this.editingBudgetSectionId;
    const payload = {
      name: this.shadowRoot.querySelector("#budget-section-name").value.trim(),
      postIds: [...form.querySelectorAll('#budget-section-post-options input[type="checkbox"]:checked')]
        .filter(input => !input.disabled)
        .map(input => input.value)
    };
    if (!payload.name) {
      this.setBudgetSectionFeedback("Saisissez un nom pour le groupe.", true);
      return;
    }
    this.budgetSectionSaving = true;
    this.renderBudgetSectionForm();
    this.setBudgetSectionFeedback("");
    try {
      const response = await this.fetchForAccount(id ? `/api/budget-sections/${id}` : "/api/budget-sections", {
        method: id ? "PUT" : "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d’enregistrer le groupe.");
      ++this.monthlyRequestId;
      this.budgetSections = [...this.budgetSections.filter(item => item.id !== result.id), result]
        .sort((first, second) => first.name.localeCompare(second.name, "fr"));
      this.editingBudgetSectionId = null;
      this.shadowRoot.querySelector("#budget-section-name").value = "";
      this.shadowRoot.querySelectorAll('#budget-section-post-options input[type="checkbox"]')
        .forEach(input => { input.checked = false; });
      this.setBudgetSectionFeedback("Groupe enregistré.");
      this.renderBudgetSectionForm();
      this.renderAnnualBudget();
      this.renderAnnualBudgetMonth();
      this.shadowRoot.querySelector("#budget-section-dialog").close();
    } catch (exception) {
      this.setBudgetSectionFeedback(exception.message, true);
    } finally {
      this.budgetSectionSaving = false;
      this.renderBudgetSectionForm();
    }
  }

  async handleBudgetSectionAction(event) {
    const edit = event.target.closest("[data-edit-budget-section]");
    if (edit) {
      const section = this.budgetSections.find(item => item.id === edit.dataset.editBudgetSection);
      if (!section) return;
      this.editingBudgetSectionId = section.id;
      this.shadowRoot.querySelector("#budget-section-name").value = section.name;
      this.renderBudgetSectionForm(section.postIds);
      this.setBudgetSectionFeedback("");
      this.shadowRoot.querySelector("#budget-section-dialog").showModal();
      this.shadowRoot.querySelector("#budget-section-name").focus();
      return;
    }
    const remove = event.target.closest("[data-delete-budget-section]");
    if (!remove) return;
    const id = remove.dataset.deleteBudgetSection;
    const section = this.budgetSections.find(item => item.id === id);
    if (!section || !window.confirm(`Supprimer le groupe « ${section.name} » ? Ses postes retourneront dans leurs sections d’origine.`)) return;
    const buttons = this.shadowRoot.querySelectorAll(`[data-delete-budget-section="${id}"], [data-edit-budget-section="${id}"]`);
    buttons.forEach(button => { button.disabled = true; });
    try {
      const response = await this.fetchForAccount(`/api/budget-sections/${id}`, { method: "DELETE" });
      if (!response.ok) {
        const problem = response.headers.get("content-type")?.includes("json") ? await response.json() : null;
        throw new Error(problem?.detail ?? problem?.title ?? "Impossible de supprimer le groupe.");
      }
      ++this.monthlyRequestId;
      this.budgetSections = this.budgetSections.filter(item => item.id !== id);
      if (this.editingBudgetSectionId === id) {
        this.editingBudgetSectionId = null;
        this.shadowRoot.querySelector("#budget-section-name").value = "";
        this.shadowRoot.querySelectorAll('#budget-section-post-options input[type="checkbox"]')
          .forEach(input => { input.checked = false; });
      }
      this.setBudgetSectionFeedback("Groupe supprimé.");
      this.renderBudgetSectionForm();
      this.renderAnnualBudget();
      this.renderAnnualBudgetMonth();
    } catch (exception) {
      this.setBudgetSectionFeedback(exception.message, true);
      buttons.forEach(button => { button.disabled = false; });
    }
  }

  setBudgetSectionFeedback(message, isError = false) {
    for (const feedback of this.shadowRoot.querySelectorAll("#budget-section-feedback, #budget-section-dialog-feedback")) {
      feedback.textContent = message;
      feedback.classList.toggle("error", isError);
      feedback.hidden = !message;
    }
  }

  renderAnnualBudget() {
    if (!this.annualBudget) return;
    const budget = this.annualBudget;
    const activePosts = budget.posts.filter(post => post.isActive);
    const narrowLayout = window.matchMedia("(max-width: 800px)").matches;
    const months = narrowLayout ? [this.selectedBudgetMonth] : Array.from({ length: 12 }, (_, index) => index + 1);
    const monthNames = months.map(month => new Intl.DateTimeFormat("fr-FR", { month: narrowLayout ? "long" : "short" })
      .format(new Date(budget.year, month - 1, 1)));
    const head = this.shadowRoot.querySelector("#annual-budget-head");
    head.replaceChildren();
    const headerRow = document.createElement("tr");
    headerRow.append(this.budgetCell("Poste", "th"));
    months.forEach((month, index) => {
      const cell = this.budgetCell(monthNames[index], "th");
      cell.className = "budget-month-column";
      headerRow.append(cell);
    });
    headerRow.append(this.budgetCell("Total annuel", "th"));
    headerRow.append(this.budgetCell("", "th"));
    head.append(headerRow);

    const body = this.shadowRoot.querySelector("#annual-budget-body");
    body.replaceChildren();
    const assignedPostIds = new Set(this.budgetSections.flatMap(section => section.postIds));
    for (const { type, expenseKind, label, emptyLabel } of BUDGET_GROUPS) {
      const sectionKey = `group:${type}:${expenseKind ?? ""}`;
      const expanded = this.annualBudgetSectionExpanded.get(sectionKey) ?? type !== "Savings";
      const sectionRow = document.createElement("tr");
      sectionRow.className = `budget-section-row ${type === "Income" ? "income" : type === "Savings" ? "savings" : ""}`;
      const sectionCell = document.createElement("th");
      sectionCell.colSpan = months.length + 3;
      this.addAnnualBudgetSectionToggle(sectionCell, label, sectionKey, expanded);
      sectionRow.append(sectionCell);
      body.append(sectionRow);

      const allGroupPosts = activePosts.filter(post => post.type === type
        && (type !== "Expense" || (post.expenseKind ?? "Variable") === expenseKind));
      const groupPosts = allGroupPosts.filter(post => !assignedPostIds.has(post.id));
      for (const post of groupPosts) {
        const row = this.annualBudgetPostRow(post, months);
        row.dataset.orderGroup = `${type}:${expenseKind ?? ""}`;
        row.dataset.orderType = type;
        if (expenseKind) row.dataset.orderExpenseKind = expenseKind;
        this.appendAnnualBudgetSectionRow(body, row, sectionKey, expanded);
      }

      if (groupPosts.length === 0 && allGroupPosts.length === 0) {
        const emptyRow = document.createElement("tr");
        emptyRow.className = "budget-empty-row";
        const emptyCell = this.budgetCell(emptyLabel, "td");
        emptyCell.colSpan = months.length + 3;
        emptyRow.append(emptyCell);
        this.appendAnnualBudgetSectionRow(body, emptyRow, sectionKey, expanded);
      }

      if (type === "Income") {
        for (const section of this.budgetSections) {
          const sectionPosts = activePosts.filter(post => section.postIds.includes(post.id));
          const sectionKey = `custom:${section.id}`;
          const expanded = this.annualBudgetSectionExpanded.get(sectionKey) ?? false;
          body.append(this.annualBudgetSectionHeader(section, sectionPosts, months));
          if (sectionPosts.length === 0) {
            const emptyRow = document.createElement("tr");
            emptyRow.className = "budget-empty-row";
            const emptyCell = this.budgetCell("Aucun poste dans cette section.", "td");
            emptyCell.colSpan = months.length + 3;
            emptyRow.append(emptyCell);
            this.appendAnnualBudgetSectionRow(body, emptyRow, sectionKey, expanded);
          }
          for (const post of sectionPosts) {
            const row = this.annualBudgetPostRow(post, months);
            row.dataset.orderGroup = `${post.type}:${post.type === "Expense" ? post.expenseKind ?? "Variable" : ""}`;
            row.dataset.orderType = post.type;
            if (post.type === "Expense") row.dataset.orderExpenseKind = post.expenseKind ?? "Variable";
            this.appendAnnualBudgetSectionRow(body, row, sectionKey, expanded);
          }
        }
      }
    }

    const archivedPosts = budget.posts.filter(post => !post.isActive);
    if (archivedPosts.length > 0) {
      const sectionKey = "archived";
      const expanded = this.annualBudgetSectionExpanded.get(sectionKey) ?? true;
      const sectionRow = document.createElement("tr");
      sectionRow.className = "budget-section-row archived";
      const sectionCell = document.createElement("th");
      sectionCell.colSpan = months.length + 3;
      this.addAnnualBudgetSectionToggle(sectionCell, "Postes archivés", sectionKey, expanded);
      sectionRow.append(sectionCell);
      body.append(sectionRow);
      for (const post of archivedPosts) {
        this.appendAnnualBudgetSectionRow(body, this.annualBudgetPostRow(post, months), sectionKey, expanded);
      }
    }

    this.renderAnnualBudgetTotals(months);
    this.renderBudgetSectionForm();
    this.shadowRoot.querySelector("#annual-budget-empty").hidden = budget.posts.length > 0;
    this.shadowRoot.querySelector(".annual-budget-table-wrap").hidden = false;
  }

  addAnnualBudgetSectionToggle(cell, label, sectionKey, expanded) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "budget-section-toggle";
    button.setAttribute("aria-expanded", String(expanded));
    const caret = document.createElement("span");
    caret.className = "budget-section-caret";
    caret.setAttribute("aria-hidden", "true");
    caret.textContent = "▸";
    const text = document.createElement("span");
    text.textContent = label;
    button.append(caret, text);
    button.addEventListener("click", () => {
      const isExpanded = button.getAttribute("aria-expanded") !== "true";
      this.annualBudgetSectionExpanded.set(sectionKey, isExpanded);
      button.setAttribute("aria-expanded", String(isExpanded));
      this.shadowRoot.querySelectorAll("#annual-budget-body tr[data-budget-section]").forEach(row => {
        if (row.dataset.budgetSection === sectionKey) row.hidden = !isExpanded;
      });
    });
    cell.append(button);
  }

  appendAnnualBudgetSectionRow(body, row, sectionKey, expanded) {
    row.dataset.budgetSection = sectionKey;
    row.hidden = !expanded;
    body.append(row);
  }

  budgetSectionIsMixed(posts) {
    return posts.some(post => post.type === "Income") && posts.some(post => post.type !== "Income");
  }

  budgetSectionSum(posts, getAmount, mixed) {
    return posts.reduce((total, post) => {
      const amount = getAmount(post) ?? 0;
      return total + (mixed && post.type !== "Income" ? -amount : amount);
    }, 0);
  }

  budgetSectionAmountCell(amount, mixed, partial = false) {
    const text = amount === null ? "" : mixed ? this.formatSignedCurrency(amount) : this.formatCurrency(amount);
    const cell = this.budgetCell(partial ? `${text} *` : text, "td");
    cell.className = "budget-section-amount";
    if (partial) {
      cell.title = "Total partiel : au moins un poste n’a pas de prévision.";
      cell.setAttribute("aria-label", `${text}, total partiel : au moins un poste n’a pas de prévision`);
    }
    return cell;
  }

  annualBudgetSectionHeader(section, posts, months) {
    const row = document.createElement("tr");
    row.className = "budget-section-row custom";
    row.dataset.customSectionId = section.id;
    const mixed = this.budgetSectionIsMixed(posts);
    const nameCell = this.budgetCell("", "th");
    nameCell.scope = "row";
    const sectionKey = `custom:${section.id}`;
    this.addAnnualBudgetSectionToggle(nameCell, section.name, sectionKey,
      this.annualBudgetSectionExpanded.get(sectionKey) ?? false);
    row.append(nameCell);

    for (const month of months) {
      const getAmount = post => post.monthlyAmounts[month - 1];
      const defined = posts.filter(post => getAmount(post) != null).length;
      row.append(this.budgetSectionAmountCell(
        defined ? this.budgetSectionSum(posts, getAmount, mixed) : null,
        mixed, defined > 0 && defined < posts.length));
    }
    const definedAmounts = posts.flatMap(post => post.monthlyAmounts).filter(amount => amount != null).length;
    row.append(this.budgetSectionAmountCell(
      definedAmounts ? this.budgetSectionSum(posts, post => post.annualTotal, mixed) : null,
      mixed, definedAmounts > 0 && definedAmounts < posts.length * 12));

    const actionCell = document.createElement("td");
    actionCell.className = "budget-actions-cell";
    const actions = document.createElement("span");
    actions.className = "budget-section-row-actions";
    const edit = this.budgetIconButton({
      label: `Modifier les postes du groupe ${section.name}`, title: "Modifier le groupe",
      dataAttribute: "editBudgetSection", paths: ["M4 20l4-1 11-11-3-3L5 16l-1 4", "M14 7l3 3"]
    });
    edit.dataset.editBudgetSection = section.id;
    const remove = this.budgetIconButton({
      label: `Supprimer le groupe ${section.name}`, title: "Supprimer le groupe",
      dataAttribute: "deleteBudgetSection", paths: ["M4 7h16", "M10 11v6", "M14 11v6", "M6 7l1 13h10l1-13", "M9 7V4h6v3"]
    });
    remove.dataset.deleteBudgetSection = section.id;
    if (this.canWriteAccount(this.selectedAccountId)) actions.append(edit, remove);
    actionCell.append(actions);
    row.append(actionCell);
    return row;
  }

  monthlyBudgetSectionHeader(section, posts) {
    const row = document.createElement("tr");
    row.className = "budget-section-row custom";
    const mixed = this.budgetSectionIsMixed(posts);
    const nameCell = this.budgetCell(section.name, "th");
    nameCell.scope = "row";
    nameCell.colSpan = 2;
    row.append(nameCell);
    const defined = posts.filter(post => post.plannedAmount !== null).length;
    row.append(this.budgetSectionAmountCell(
      defined ? this.budgetSectionSum(posts, post => post.plannedAmount, mixed) : null,
      mixed, defined > 0 && defined < posts.length));
    const unmapped = posts.some(post => post.actualAmount === null);
    if (unmapped) {
      const cell = this.budgetCell("À rapprocher", "td");
      cell.className = "budget-section-amount";
      row.append(cell);
    } else {
      row.append(this.budgetSectionAmountCell(
        posts.length ? this.budgetSectionSum(posts, post => post.actualAmount, mixed) : null, mixed));
    }
    const comparable = !unmapped && posts.some(post => post.varianceAmount !== null);
    row.append(this.budgetSectionAmountCell(
      comparable ? this.budgetSectionSum(posts, post => post.varianceAmount, mixed) : null,
      true, comparable && defined < posts.length));
    return row;
  }

  annualBudgetPostRow(post, months) {
    const inlineCopy = months.length > 1;
    const canWrite = this.canWriteAccount(this.selectedAccountId);
    const row = document.createElement("tr");
    row.dataset.postId = post.id;
    if (!post.isActive) row.className = "budget-archived-row";

    const nameCell = document.createElement("td");
    const nameControls = document.createElement("div");
    nameControls.className = "budget-post-name-controls";
    if (post.isActive && canWrite) {
      const handle = document.createElement("button");
      handle.type = "button";
      handle.className = "secondary-button icon-button";
      const typeLabel = BUDGET_GROUPS.find(group => group.type === post.type)?.typeLabel ?? post.type;
      handle.setAttribute("aria-label", `Déplacer ${post.name}, ${typeLabel}. Utilisez les flèches haut et bas pour changer sa position`);
      handle.title = "Glisser pour déplacer, ou utiliser les flèches haut et bas";
      handle.dataset.movePost = "";
      handle.classList.add(
        "budget-drag-handle",
        post.type === "Income" ? "budget-drag-handle-income"
          : post.type === "Savings" ? "budget-drag-handle-savings"
            : "budget-drag-handle-expense"
      );
      handle.draggable = true;
      nameControls.append(handle);
    }
    const nameInput = document.createElement("input");
    nameInput.type = "text";
    nameInput.maxLength = 100;
    nameInput.value = post.name;
    nameInput.disabled = !post.isActive;
    nameInput.readOnly = !canWrite;
    nameInput.dataset.postName = "";
    nameInput.setAttribute("aria-label", `Nom du poste, ${post.name}`);
    nameControls.append(nameInput);
    nameCell.append(nameControls);
    row.append(nameCell);

    for (const month of months) {
      const cell = document.createElement("td");
      cell.className = "budget-month-column";
      const input = document.createElement("input");
      input.type = "number";
      input.min = "0";
      input.step = "0.01";
      input.inputMode = "decimal";
      input.value = post.monthlyAmounts[month - 1] ?? "";
      input.disabled = !post.isActive;
      input.readOnly = !canWrite;
      input.dataset.monthAmount = "";
      input.dataset.month = month;
      input.setAttribute("aria-label", `${post.name}, ${new Intl.DateTimeFormat("fr-FR", { month: "long" })
        .format(new Date(this.annualBudget.year, month - 1, 1))}`);
      cell.append(input);
      if (canWrite && inlineCopy && post.isActive && month < 12) {
        cell.classList.add("budget-month-editable");
        const copy = this.budgetIconButton({
          label: `Recopier le montant de ${post.name} sur les mois suivants`,
          title: "Recopier ce montant sur les mois suivants",
          dataAttribute: "copyForward",
          paths: ["M5 12h14", "M13 6l6 6-6 6"]
        });
        copy.dataset.month = month;
        copy.classList.add("budget-inline-copy");
        cell.append(copy);
      }
      row.append(cell);
    }

    const totalCell = document.createElement("td");
    totalCell.className = "amount";
    totalCell.dataset.postTotal = "";
    totalCell.textContent = this.formatCurrency(post.annualTotal);
    row.append(totalCell);

    const actionCell = document.createElement("td");
    actionCell.className = "budget-actions-cell";
    if (canWrite && post.isActive && !inlineCopy) {
      actionCell.append(this.budgetIconButton({
        label: `Recopier le montant de ${post.name} sur les mois suivants`,
        title: "Recopier le montant du dernier mois modifié sur les mois suivants",
        dataAttribute: "copyForward",
        paths: ["M5 12h14", "M13 6l6 6-6 6"]
      }));
    }
    const deleteButton = this.budgetIconButton({
      label: `Supprimer le poste ${post.name}`,
      title: "Supprimer le poste",
      dataAttribute: "deletePost",
      paths: ["M4 7h16", "M10 11v6", "M14 11v6", "M6 7l1 13h10l1-13", "M9 7V4h6v3"]
    });
    deleteButton.classList.add("budget-post-delete");
    if (canWrite) actionCell.append(deleteButton);
    row.append(actionCell);

    return row;
  }

  budgetIconButton({ label, title, dataAttribute, paths }) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "secondary-button icon-button";
    button.title = title;
    button.dataset[dataAttribute] = "";
    button.setAttribute("aria-label", label);
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    for (const definition of paths) {
      const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
      path.setAttribute("d", definition);
      svg.append(path);
    }
    button.append(svg);
    return button;
  }

  renderAnnualBudgetTotals(months) {
    const incomeTotal = this.annualBudgetTypeTotal("Income");
    const expenseTotal = this.annualBudgetTypeTotal("Expense");
    const savingsTotal = this.annualBudgetTypeTotal("Savings");
    const availableTotal = this.annualBudget.availableTotal;
    const types = [
      ["Income", "Total revenus"],
      ["Expense", "Total dépenses"],
      ["Savings", "Total épargne prévue"],
      ["Available", "Total"]
    ];
    const foot = this.shadowRoot.querySelector("#annual-budget-foot");
    foot.replaceChildren();
    for (const [type, label] of types) {
      const row = document.createElement("tr");
      row.className = type === "Available" ? "budget-available-row" : "budget-total-row";
      row.append(this.budgetCell(label, "th"));
      for (const month of months) {
        const amount = this.monthlyBudgetTotal(type, month);
        const cell = this.budgetCell(this.formatCurrency(amount), "td");
        cell.className = "amount budget-month-column";
        if (type === "Available") {
          const balanceClass = this.budgetBalanceClass(amount);
          if (balanceClass) {
            cell.classList.add(balanceClass);
          }
        }
        row.append(cell);
      }
      const annualTotal = type === "Available"
        ? availableTotal
        : type === "Income"
          ? incomeTotal
          : type === "Expense"
            ? expenseTotal
            : savingsTotal;
      row.append(this.budgetCell(this.formatCurrency(annualTotal), "td"));
      row.lastChild.className = "amount";
      if (type === "Available") {
        const balanceClass = this.budgetBalanceClass(annualTotal);
        if (balanceClass) {
          row.lastChild.classList.add(balanceClass);
        }
      }
      row.append(this.budgetCell("", "td"));
      foot.append(row);
    }

    this.appendAnnualBudgetBalanceRow(
      foot,
      "Report du mois précédent",
      "CarryForward",
      months,
      null,
      "budget-carry-forward-row"
    );
    this.appendAnnualBudgetBalanceRow(
      foot,
      "Total attendu",
      "MonthlyNet",
      months,
      null,
      "budget-month-result-row"
    );

  }

  appendAnnualBudgetBalanceRow(foot, label, totalType, months, annualTotal, rowClass) {
    const row = document.createElement("tr");
    row.className = rowClass;
    row.append(this.budgetCell(label, "th"));
    for (const month of months) {
      const amount = totalType === "CarryForward"
        ? this.monthlyBudgetTotal(totalType, month)
        : this.monthlyBudgetTotal("Available", month)
          + this.monthlyBudgetTotal("CarryForward", month);
      const cell = this.budgetCell(this.formatCurrency(amount), "td");
      cell.className = "amount budget-month-column";
      const balanceClass = this.budgetBalanceClass(amount);
      if (balanceClass) {
        cell.classList.add(balanceClass);
      }
      row.append(cell);
    }
    row.append(this.budgetCell(
      annualTotal === null ? "—" : this.formatCurrency(annualTotal),
      "td"
    ));
    row.lastChild.className = "amount";
    row.append(this.budgetCell("", "td"));
    foot.append(row);
  }

  budgetBalanceClass(amount) {
    return amount > 0 ? "budget-balance-positive" : amount < 0 ? "budget-balance-negative" : "";
  }

  annualBudgetTypeTotal(type) {
    return this.annualBudget.posts
      .filter(post => post.isActive && post.type === type)
      .reduce((total, post) => total + Math.round(post.annualTotal * 100), 0) / 100;
  }

  monthlyBudgetTotal(type, month) {
    if (type === "CarryForward") {
      return this.annualBudget.plannedCarryForwardAmounts[month - 1];
    }
    const totalFor = postType => this.annualBudget.posts
      .filter(post => post.isActive && post.type === postType)
      .reduce((total, post) => total + Math.round((post.monthlyAmounts[month - 1] ?? 0) * 100), 0);
    const income = totalFor("Income");
    const expense = totalFor("Expense");
    const savings = totalFor("Savings");
    const total = type === "Income" ? income
      : type === "Expense" ? expense
        : type === "Savings" ? savings
          : income - expense - savings;
    return total / 100;
  }

  renderAnnualBudgetMonth() {
    if (!this.annualBudgetMonth) return;
    const summary = this.annualBudgetMonth;
    const periodKey = `${summary.year}-${summary.month}`;
    const samePeriod = this.renderedMonthlyPeriod === periodKey;
    const openedPosts = new Set(samePeriod
      ? [...this.shadowRoot.querySelectorAll("#budget-monthly-body tr[data-post-id] details[open]")]
        .map(details => details.closest("tr[data-post-id]").dataset.postId)
      : []);
    const unassignedOpen = samePeriod && Boolean(this.shadowRoot.querySelector("#budget-unassigned details[open]"));
    this.renderedMonthlyPeriod = periodKey;
    const body = this.shadowRoot.querySelector("#budget-monthly-body");
    body.replaceChildren();
    const assigned = new Set(this.budgetSections.flatMap(section => section.postIds));
    const groups = BUDGET_GROUPS.map(group => {
      const allPosts = summary.posts.filter(post => post.type === group.type
        && (group.type !== "Expense" || (post.expenseKind ?? "Variable") === group.expenseKind));
      return { ...group, allPosts, posts: allPosts.filter(post => !assigned.has(post.id)) };
    });
    groups.splice(1, 0, ...this.budgetSections.map(section => ({
      label: section.name,
      emptyLabel: "Aucun poste dans cette section",
      section,
      posts: summary.posts.filter(post => section.postIds.includes(post.id))
    })));
    for (const { type, label, emptyLabel, section, posts, allPosts } of groups) {
      const sectionRow = section
        ? this.monthlyBudgetSectionHeader(section, posts)
        : document.createElement("tr");
      if (!section) {
        sectionRow.className = `budget-section-row ${type === "Income" ? "income" : type === "Savings" ? "savings" : ""}`;
        const sectionCell = this.budgetCell(label, "th");
        sectionCell.colSpan = 5;
        sectionRow.append(sectionCell);
      }
      body.append(sectionRow);

      if (posts.length === 0 && (section || allPosts.length === 0)) {
        const row = document.createElement("tr");
        const emptyCell = this.budgetCell(emptyLabel, "td");
        emptyCell.colSpan = 5;
        row.append(emptyCell);
        body.append(row);
      }

      for (const post of posts) {
        const row = document.createElement("tr");
        const typeLabel = BUDGET_GROUPS.find(group => group.type === post.type)?.typeLabel ?? post.type;
        row.append(this.budgetCell(typeLabel, "td"), this.budgetCell(post.name, "td"));
        row.lastChild.className = "budget-month-post-name";
        row.append(this.budgetCell(
          post.plannedAmount === null ? "—" : this.formatCurrency(post.plannedAmount),
          "td"
        ));
        const actualCell = document.createElement("td");
        if (post.actualAmount === null) {
          actualCell.textContent = "À rapprocher";
          actualCell.className = "budget-unmapped";
        } else {
          actualCell.textContent = this.formatCurrency(post.actualAmount);
          if (post.transactionCount > 0) {
            const details = this.budgetTransactionDetails(post.transactions, `${post.transactionCount} opération${post.transactionCount === 1 ? "" : "s"}`);
            details.open = openedPosts.has(post.id);
            actualCell.append(details);
          }
        }
        row.append(actualCell);
        const varianceCell = document.createElement("td");
        if (post.varianceAmount === null) {
          varianceCell.textContent = "—";
        } else {
          const roundedVariance = Math.round(post.varianceAmount * 100);
          const varianceBadge = document.createElement("span");
          varianceBadge.className = `budget-variance-badge ${roundedVariance > 0 ? "over" : roundedVariance < 0 ? "under" : "within"}`;
          const varianceValue = document.createElement("span");
          varianceValue.textContent = this.formatSignedCurrency(post.varianceAmount);
          varianceCell.className = "budget-variance-cell";
          varianceBadge.append(varianceValue);
          if (roundedVariance === 0) {
            const check = document.createElementNS("http://www.w3.org/2000/svg", "svg");
            check.setAttribute("viewBox", "0 0 24 24");
            check.setAttribute("role", "img");
            check.setAttribute("aria-label", "Prévu aligné sur le réalisé");
            const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
            path.setAttribute("d", "M5 12l5 5L19 7");
            check.append(path);
            varianceBadge.append(check);
          } else if (post.actualAmount >= 0) {
            varianceBadge.append(this.alignPlannedButton(post));
          }
          varianceCell.append(varianceBadge);
        }
        row.append(varianceCell);
        row.dataset.postId = post.id;
        body.append(row);
      }
    }

    body.onclick = event => {
      const button = event.target.closest("[data-align-planned]");
      if (button) this.alignPlannedWithActual(button);
    };

    const unassigned = this.shadowRoot.querySelector("#budget-unassigned");
    unassigned.replaceChildren();
    unassigned.hidden = summary.unassignedTransactionCount === 0;
    if (summary.unassignedTransactionCount > 0) {
      const heading = document.createElement("div");
      heading.className = "budget-unassigned-heading";
      const title = document.createElement("strong");
      title.textContent = `${summary.unassignedTransactionCount} opération${summary.unassignedTransactionCount === 1 ? "" : "s"} non rapprochée${summary.unassignedTransactionCount === 1 ? "" : "s"}`;
      const amount = document.createElement("span");
      amount.textContent = `Revenus ${this.formatCurrency(summary.unassignedIncomeTotal)} · Dépenses ${this.formatCurrency(summary.unassignedExpenseTotal)}`;
      heading.append(title, amount);
      const feedback = document.createElement("p");
      feedback.className = "feedback error";
      feedback.setAttribute("role", "status");
      feedback.setAttribute("aria-live", "polite");
      feedback.hidden = true;
      const details = this.budgetTransactionDetails(summary.unassignedTransactions, "Voir les opérations à rapprocher", feedback);
      details.open = unassignedOpen;
      unassigned.append(heading, feedback, details);
      const help = document.createElement("p");
      help.textContent = "Rattachez leurs catégories au poste correspondant dans la colonne « Catégories réelles » du suivi mensuel pour les inclure dans les comparaisons.";
      unassigned.append(help);
    }
  }

  alignPlannedButton(post) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "secondary-button align-planned-button";
    button.dataset.alignPlanned = post.id;
    button.title = "Aligne le poste budgétaire avec le réel pour ce mois-ci";
    button.setAttribute("aria-label", `Aligner le prévu du poste ${post.name} sur le réalisé (${this.formatCurrency(post.actualAmount)})`);
    const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    icon.setAttribute("viewBox", "0 0 24 24");
    icon.setAttribute("aria-hidden", "true");
    for (const definition of ["M5 9h14", "M5 15h14"]) {
      const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
      path.setAttribute("d", definition);
      icon.append(path);
    }
    button.append(icon);
    return button;
  }

  async alignPlannedWithActual(button) {
    const post = this.annualBudgetMonth?.posts.find(item => item.id === button.dataset.alignPlanned);
    if (!post || post.actualAmount === null) return;
    const feedback = this.shadowRoot.querySelector("#budget-month-feedback");
    const { year, month } = this.annualBudgetMonth;
    button.disabled = true;
    feedback.hidden = true;
    try {
      const response = await this.fetchForAccount(`/api/annual-budgets/${year}/posts/${post.id}/months/${month}`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ amount: Math.round(post.actualAmount * 100) / 100 })
      });
      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        throw new Error(problem?.detail ?? problem?.title ?? "Impossible d’aligner le prévu sur le réalisé.");
      }
      await Promise.all([this.loadAnnualBudgetMonth(), this.loadAnnualBudget()]);
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
      button.disabled = false;
    }
  }

  budgetTransactionDetails(transactions, summaryText, mappingFeedback = null) {
    const details = document.createElement("details");
    details.className = "budget-transaction-details";
    const summary = document.createElement("summary");
    summary.textContent = summaryText;
    details.append(summary);
    const table = document.createElement("table");
    const head = document.createElement("thead");
    const header = document.createElement("tr");
    for (const label of ["Date", "Opération", "Compte", "Type", "Montant", ""]) {
      header.append(this.budgetCell(label, "th"));
    }
    head.append(header);
    const tableBody = document.createElement("tbody");
    for (const transaction of transactions) tableBody.append(this.transactionRow(transaction, this.transactionOpenCell(transaction, mappingFeedback)));
    table.append(head, tableBody);
    details.append(table);
    return details;
  }

  budgetCell(text, tagName) {
    const cell = document.createElement(tagName);
    cell.textContent = text;
    return cell;
  }

  async createAnnualBudgetPost(event) {
    event.preventDefault();
    const nameInput = this.shadowRoot.querySelector("#annual-budget-post-name");
    const type = this.shadowRoot.querySelector("#annual-budget-post-type").value;
    try {
      const response = await this.fetchForAccount(`/api/annual-budgets/posts`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name: nameInput.value.trim(),
          type,
          expenseKind: type === "Expense"
            ? this.shadowRoot.querySelector("#annual-budget-expense-kind").value
            : null
        })
      });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d’ajouter le poste.");
      nameInput.value = "";
      await Promise.all([this.loadAnnualBudget(), this.loadMapping()]);
      this.setAnnualBudgetFeedback(`Poste « ${result.name} » ajouté.`);
      this.shadowRoot.querySelector("#annual-budget-post-dialog").close();
    } catch (exception) {
      this.setAnnualBudgetFeedback(exception.message, true);
      const feedback = this.shadowRoot.querySelector("#annual-budget-dialog-feedback");
      feedback.textContent = exception.message;
      feedback.classList.add("error");
      feedback.hidden = false;
    }
  }

  async handleAnnualBudgetChange(event) {
    const input = event.target;
    const row = input.closest("[data-post-id]");
    if (!row) return;
    const post = this.annualBudget?.posts.find(item => item.id === row.dataset.postId)
      ?? this.monthlyBudget?.posts.find(item => item.id === row.dataset.postId);
    if (!post) return;
    try {
      let response;
      if (input.matches("[data-post-name]")) {
        response = await this.fetchForAccount(`/api/annual-budgets/posts/${post.id}`, {
          method: "PUT",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            name: row.querySelector("[data-post-name]").value.trim(),
            type: post.type,
            expenseKind: post.type === "Expense" ? post.expenseKind ?? "Variable" : null
          })
        });
      } else if (input.matches("[data-month-amount]")) {
        const month = input.dataset.month;
        response = input.value === ""
          ? await this.fetchForAccount(`/api/annual-budgets/${this.annualBudget.year}/posts/${post.id}/months/${month}`, { method: "DELETE" })
          : await this.fetchForAccount(`/api/annual-budgets/${this.annualBudget.year}/posts/${post.id}/months/${month}`, {
            method: "PUT",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ amount: Number(input.value) })
          });
      } else {
        return;
      }

      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d’enregistrer cette modification.");
      const index = this.annualBudget.posts.findIndex(item => item.id === result.id);
      if (index < 0) throw new Error("Le poste modifié est absent du budget affiché.");
      this.annualBudget.posts[index] = result;
      row.querySelector("[data-post-total]").textContent = this.formatCurrency(result.annualTotal);
      const section = this.budgetSections.find(item => item.postIds.includes(result.id));
      if (section) {
        const header = this.shadowRoot.querySelector(`[data-custom-section-id="${section.id}"]`);
        const posts = this.annualBudget.posts.filter(item => item.isActive && section.postIds.includes(item.id));
        const months = window.matchMedia("(max-width: 800px)").matches
          ? [this.selectedBudgetMonth]
          : Array.from({ length: 12 }, (_, monthIndex) => monthIndex + 1);
        if (header) header.replaceWith(this.annualBudgetSectionHeader(section, posts, months));
      }
      this.renderAnnualBudgetTotals(
        window.matchMedia("(max-width: 800px)").matches
          ? [this.selectedBudgetMonth]
          : Array.from({ length: 12 }, (_, monthIndex) => monthIndex + 1)
      );
      this.setAnnualBudgetFeedback("Modification enregistrée.");
      await Promise.all([
        this.loadAnnualBudgetMonth(),
        ...(input.matches("[data-post-name]") ? [this.loadMapping()] : [])
      ]);
    } catch (exception) {
      this.setAnnualBudgetFeedback(exception.message, true);
      await this.loadAnnualBudget();
    }
  }

  async loadMapping() {
    const requestId = ++this.mappingRequestId;
    try {
      const year = this.annualBudget?.year ?? new Date().getFullYear();
      const [budgetResponse, orphansResponse, categoriesResponse, transactionsResponse] = await Promise.all([
        this.fetchForAccount(`/api/annual-budgets/${year}`),
        this.fetchForAccount("/api/categories/orphans"),
        this.fetchCategories(),
        this.apiFetch("/api/transactions")
      ]);
      if (!budgetResponse.ok || !orphansResponse.ok || !categoriesResponse.ok || !transactionsResponse.ok) throw new Error("Impossible de charger le rapprochement.");
      const [budget, orphans, categories, transactions] = await Promise.all([
        budgetResponse.json(), orphansResponse.json(), categoriesResponse.json(), transactionsResponse.json()
      ]);
      if (requestId !== this.mappingRequestId) return false;
      this.mappingPosts = budget.posts.filter(post => post.isActive);
      this.mappingOrphans = orphans;
      this.mappingMultiCategories = categories.filter(category => category.isMultiPost);
      this.mappingTransactions = transactions.filter(transaction => transaction.accountId === this.selectedAccountId);
      this.renderMapping();
      if (this.transactionDetailId) this.updateTransactionDetailPost();
      return true;
    } catch (exception) {
      if (requestId === this.mappingRequestId) this.setMappingFeedback(exception.message, true);
      return false;
    }
  }

  setMappingFeedback(message, isError = false) {
    const feedback = this.shadowRoot.querySelector("#mapping-feedback");
    feedback.textContent = message;
    feedback.className = isError ? "feedback error" : "feedback";
    feedback.hidden = !message;
  }

  renderMapping() {
    const canWrite = this.canWriteAccount(this.selectedAccountId);
    for (const badge of this.shadowRoot.querySelectorAll(".mapping-badge")) {
      const count = this.mappingOrphans.length;
      badge.textContent = String(count);
      badge.setAttribute("aria-label", `${count} catégorie${count === 1 ? "" : "s"} à rapprocher`);
      badge.hidden = count === 0;
    }

    const orphans = this.shadowRoot.querySelector("#mapping-orphans");
    orphans.replaceChildren();
    const orphansTitle = document.createElement("h3");
    orphansTitle.textContent = `À rattacher (${this.mappingOrphans.length})`;
    orphans.append(orphansTitle);
    if (this.mappingOrphans.length === 0) {
      const empty = document.createElement("p");
      empty.className = "mapping-empty";
      empty.textContent = "Aucune catégorie normale à rattacher.";
      orphans.append(empty);
    }
    for (const orphan of this.mappingOrphans) {
      const row = document.createElement("div");
      row.className = "mapping-orphan";
      row.dataset.categoryId = orphan.id;
      const name = document.createElement("strong");
      name.textContent = orphan.name;
      const detail = document.createElement("span");
      detail.textContent = `${orphan.transactionCount} opération${orphan.transactionCount === 1 ? "" : "s"} · ${this.formatCurrency(orphan.totalAmount)}`;
      const select = document.createElement("select");
      select.dataset.mappingPostSelect = "";
      select.setAttribute("aria-label", `Poste pour la catégorie ${orphan.name}`);
      const placeholder = document.createElement("option");
      placeholder.value = "";
      placeholder.textContent = "Choisir un poste…";
      select.append(placeholder);
      for (const { type, expenseKind, label } of BUDGET_GROUPS) {
        const posts = this.mappingPosts
          .filter(post => post.type === type
            && (type !== "Expense" || (post.expenseKind ?? "Variable") === expenseKind))
          .sort((first, second) => first.name.localeCompare(second.name, "fr", { sensitivity: "base" }));
        if (posts.length === 0) continue;
        const optgroup = document.createElement("optgroup");
        optgroup.label = label;
        for (const post of posts) {
          const option = document.createElement("option");
          option.value = post.id;
          option.textContent = post.name;
          optgroup.append(option);
        }
        select.append(optgroup);
      }
      const postPicker = this.createMappingPostPicker(select, `Rechercher un poste pour la catégorie ${orphan.name}`);
      const button = document.createElement("button");
      button.type = "button";
      button.className = "secondary-button mapping-attach-button";
      button.dataset.attachCategory = "";
      button.title = "Rattacher au poste";
      button.setAttribute("aria-label", `Rattacher la catégorie ${orphan.name} au poste choisi`);
      button.append(this.mappingLinkIcon());
      const heading = document.createElement("div");
      heading.className = "mapping-orphan-heading";
      heading.append(name, detail);
      if (canWrite) heading.append(this.multiPostButton(orphan));
      const controls = document.createElement("div");
      controls.className = "mapping-orphan-controls";
      controls.append(postPicker, button);
      row.append(heading);
      if (canWrite) row.append(controls);
      orphans.append(row);
    }

    const posts = this.shadowRoot.querySelector("#mapping-posts");
    posts.replaceChildren();
    for (const { type, label } of [
      { type: "Income", label: "Revenus" },
      { type: "Expense", label: "Dépenses" },
      { type: "Savings", label: "Épargne" }
    ]) {
      const group = this.mappingPosts.filter(post => post.type === type);
      if (group.length === 0) continue;
      const title = document.createElement("h3");
      title.textContent = label;
      posts.append(title);
      for (const post of group) {
        const row = document.createElement("div");
        row.className = "mapping-post";
        const name = document.createElement("strong");
        name.textContent = post.name;
        const pills = document.createElement("div");
        pills.className = "mapping-pills";
        if (post.categories.length === 0) {
          const none = document.createElement("span");
          none.className = "mapping-empty";
          none.textContent = "Aucune catégorie rattachée";
          pills.append(none);
        }
        for (const category of post.categories) {
          const pill = document.createElement("span");
          pill.className = "mapping-pill";
          pill.dataset.categoryId = category.id;
          pill.append(document.createTextNode(category.name));
          const remove = document.createElement("button");
          remove.type = "button";
          remove.dataset.detachCategory = category.id;
          remove.dataset.postId = post.id;
          remove.textContent = "×";
          remove.setAttribute("aria-label", `Détacher ${category.name} du poste ${post.name}`);
          if (canWrite) pill.append(remove);
          pills.append(pill);
        }
        row.append(name, pills);
        posts.append(row);
      }
    }
    this.renderMultiPostCategories();
  }

  multiPostButton(category) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "secondary-button mapping-multi-button";
    button.dataset.enableMultiPost = category.id;
    button.dataset.categoryName = category.name;
    button.textContent = "Multi-postes";
    button.setAttribute("aria-label", `Activer multi-postes pour ${category.name}`);
    return button;
  }

  renderMultiPostCategories() {
    const canWrite = this.canWriteAccount(this.selectedAccountId);
    const container = this.shadowRoot.querySelector("#mapping-multi");
    container.replaceChildren();
    for (const category of this.mappingMultiCategories) {
      const section = document.createElement("section");
      section.className = "panel mapping-multi-section";
      section.dataset.categoryId = category.id;
      const heading = document.createElement("div");
      heading.className = "panel-head";
      const title = document.createElement("h2");
      title.id = `mapping-multi-title-${category.id}`;
      title.textContent = category.name;
      section.setAttribute("aria-labelledby", title.id);
      const disable = document.createElement("button");
      disable.type = "button";
      disable.className = "secondary-button mapping-disable-multi-button";
      disable.dataset.disableMultiPost = category.id;
      disable.dataset.categoryName = category.name;
      disable.textContent = "Quitter le mode multi-postes";
      disable.setAttribute("aria-label", `Quitter le mode multi-postes pour ${category.name}`);
      heading.append(title);
      if (canWrite) heading.append(disable);
      const body = document.createElement("div");
      body.className = "mapping-multi-body";
      section.append(heading, body);
      const transactions = this.mappingTransactions.filter(transaction => transaction.categoryId === category.id);
      if (transactions.length === 0) {
        const empty = document.createElement("p");
        empty.className = "mapping-empty";
        empty.textContent = "Aucune opération dans cette catégorie.";
        body.append(empty);
      }
      for (const transaction of transactions) {
        const form = document.createElement("form");
        form.className = "mapping-multi-transaction";
        form.dataset.transactionId = transaction.id;
        const details = document.createElement("div");
        details.className = "mapping-multi-details";
        const operation = document.createElement("strong");
        operation.textContent = transaction.details || transaction.label;
        const info = document.createElement("span");
        info.textContent = `${this.formatDate(transaction.date)} · ${this.formatAmount(transaction.amount, transaction.type)} · ${transaction.accountName ?? transaction.accountLabel ?? "Compte inconnu"}`;
        const open = this.transactionOpenButton(transaction);
        open.addEventListener("click", async () => {
          if (!canWrite || await this.saveMultiPostTransaction({ target: open, type: "open" })) this.openTransaction(transaction.id);
        });
        details.append(operation, info);
        const descriptionLabel = document.createElement("label");
        descriptionLabel.textContent = "Libellé";
        const description = document.createElement("input");
        description.name = "description";
        description.maxLength = 200;
        description.placeholder = "Ex. charnière de meuble";
        description.value = transaction.budgetDescription ?? "";
        description.readOnly = !canWrite;
        if (canWrite) description.addEventListener("blur", event => this.saveMultiPostTransaction(event));
        descriptionLabel.append(description);
        const postField = document.createElement("div");
        postField.className = "mapping-multi-post-field";
        postField.dataset.unassigned = String(!transaction.budgetPostId);
        const postFieldLabel = document.createElement("span");
        postFieldLabel.textContent = "Poste budgétaire";
        const select = document.createElement("select");
        select.name = "budgetPostId";
        select.setAttribute("aria-label", "Poste budgétaire");
        select.addEventListener("blur", event => this.saveMultiPostTransaction(event));
        select.append(this.option("", "À rapprocher"));
        for (const { type, expenseKind, label } of BUDGET_GROUPS) {
          if ((type === "Income") !== (transaction.type === "Income")) continue;
          const posts = this.mappingPosts.filter(post => post.type === type
            && (type !== "Expense" || (post.expenseKind ?? "Variable") === expenseKind))
            .sort((first, second) => first.name.localeCompare(second.name, "fr", { sensitivity: "base" }));
          if (posts.length === 0) continue;
          const group = document.createElement("optgroup");
          group.label = label;
          for (const post of posts) group.append(this.option(post.id, post.name));
          select.append(group);
        }
        select.value = transaction.budgetPostId ?? "";
        if (canWrite) {
          postField.append(postFieldLabel, this.createMappingPostPicker(
            select,
            `Rechercher un poste pour l’opération ${transaction.details || transaction.label}`
          ));
        } else {
          const value = document.createElement("span");
          value.textContent = select.selectedOptions[0]?.textContent ?? "À rapprocher";
          postField.append(postFieldLabel, value);
        }
        form.append(details, descriptionLabel, postField, open);
        body.append(form);
      }
      container.append(section);
    }
  }

  async handleMappingClick(event) {
    const attach = event.target.closest("[data-attach-category]");
    const detach = event.target.closest("[data-detach-category]");
    const multiPost = event.target.closest("[data-enable-multi-post]");
    const disableMultiPost = event.target.closest("[data-disable-multi-post]");
    if (disableMultiPost) {
      if (!window.confirm(`Quitter le mode multi-postes pour « ${disableMultiPost.dataset.categoryName} » sur ce compte ? Les postes attribués à ses opérations seront retirés et la catégorie sera à rattacher à un poste. Les libellés déjà enregistrés seront conservés ; les modifications non enregistrées seront perdues.`)) return;
      disableMultiPost.disabled = true;
      try {
        const response = await this.fetchForAccount(`/api/categories/${disableMultiPost.dataset.disableMultiPost}/multi-post`, { method: "DELETE" });
        if (!response.ok) throw new Error("Impossible de quitter le mode multi-postes.");
        if (!await this.loadMapping()) {
          disableMultiPost.disabled = false;
          return;
        }
        if (this.annualBudget) await this.loadAnnualBudgetMonth();
        this.setMappingFeedback("Mode multi-postes désactivé. La catégorie est à rattacher.");
      } catch (exception) {
        disableMultiPost.disabled = false;
        this.setMappingFeedback(exception.message, true);
      }
    } else if (multiPost) {
      if (!window.confirm(`Activer le mode multi-postes pour « ${multiPost.dataset.categoryName} » sur ce compte ? Son rattachement sera supprimé et ses opérations seront à rapprocher individuellement.`)) return;
      multiPost.disabled = true;
      try {
        const response = await this.fetchForAccount(`/api/categories/${multiPost.dataset.enableMultiPost}/multi-post`, { method: "PUT" });
        if (!response.ok) throw new Error("Impossible d’activer le mode multi-postes.");
        await this.loadMapping();
        if (this.annualBudget) await this.loadAnnualBudgetMonth();
        this.setMappingFeedback("Mode multi-postes activé. Rattachez les opérations individuellement.");
      } catch (exception) {
        multiPost.disabled = false;
        this.setMappingFeedback(exception.message, true);
      }
    } else if (attach) {
      const row = attach.closest("[data-category-id]");
      const postId = row.querySelector("[data-mapping-post-select]").value;
      if (!postId) {
        this.setMappingFeedback("Choisissez un poste avant de rattacher la catégorie.", true);
        return;
      }
      const post = this.mappingPosts.find(item => item.id === postId);
      await this.saveMapping(post, [...post.categories.map(category => category.id), row.dataset.categoryId]);
    } else if (detach) {
      const post = this.mappingPosts.find(item => item.id === detach.dataset.postId);
      await this.saveMapping(post, post.categories.map(category => category.id).filter(id => id !== detach.dataset.detachCategory));
    }
  }

  async saveMultiPostTransaction(event) {
    const form = event.target.closest(".mapping-multi-transaction");
    if (!form) return false;
    if (event.type === "submit") event.preventDefault();
    if (form.savePromise) {
      form.dataset.savePending = "true";
      return form.savePromise;
    }
    form.savePromise = (async () => {
      try {
        do {
          form.dataset.savePending = "false";
          const post = form.querySelector('[name="budgetPostId"]');
          const description = form.querySelector('[name="description"]');
          const postId = post.value || null;
          const descriptionValue = description.value.trim() || null;
          const transaction = this.mappingTransactions.find(item => item.id === form.dataset.transactionId);
          if (transaction?.budgetPostId === postId && transaction.budgetDescription === descriptionValue) continue;
          const response = await this.fetchForAccount(`/api/transactions/${form.dataset.transactionId}/budget-assignment`, {
            method: "PUT",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ budgetPostId: postId, description: description.value })
          });
          if (!response.ok) {
            const problem = await response.json();
            throw new Error(problem.detail ?? problem.title ?? "Impossible d’enregistrer l’opération.");
          }
          if (transaction) {
            transaction.budgetPostId = postId;
            transaction.budgetDescription = descriptionValue;
          }
          form.querySelector(".mapping-multi-post-field").dataset.unassigned = String(!postId);
          this.setMappingFeedback("Opération enregistrée.");
          if (this.annualBudget) await this.loadAnnualBudgetMonth();
        } while (form.dataset.savePending === "true");
        return true;
      } catch (exception) {
        this.setMappingFeedback(exception.message, true);
        return false;
      } finally {
        delete form.dataset.savePending;
      }
    })();
    try {
      return await form.savePromise;
    } finally {
      delete form.savePromise;
    }
  }

  createMappingPostPicker(select, searchLabel) {
    select.size = 6;
    const picker = document.createElement("details");
    picker.className = "category-picker mapping-post-picker";
    const summary = document.createElement("summary");
    summary.textContent = select.selectedOptions[0]?.textContent ?? "";
    summary.setAttribute("aria-label", `${select.getAttribute("aria-label")}: ${summary.textContent}`);
    const search = document.createElement("input");
    search.type = "search";
    search.placeholder = "Rechercher un poste";
    search.setAttribute("aria-label", searchLabel);
    const noResults = document.createElement("p");
    noResults.className = "category-search-empty";
    noResults.textContent = "Aucun poste correspondant.";
    noResults.hidden = true;
    picker.append(summary, search, select, noResults);
    picker.addEventListener("toggle", () => {
      if (!picker.open) return;
      for (const other of this.shadowRoot.querySelectorAll(".category-picker[open]")) {
        if (other !== picker) other.open = false;
      }
      search.value = "";
      this.filterMappingPosts(search, select, noResults);
      search.focus();
    });
    search.addEventListener("input", () => this.filterMappingPosts(search, select, noResults));
    picker.addEventListener("keydown", event => {
      if (event.key === "Escape" && picker.open) {
        event.preventDefault();
        picker.open = false;
        summary.focus();
      } else if (event.key === "ArrowDown" && event.target === search) {
        event.preventDefault();
        select.focus();
      }
    });
    select.addEventListener("change", () => {
      summary.textContent = select.selectedOptions[0]?.textContent ?? "";
      summary.setAttribute("aria-label", `${select.getAttribute("aria-label")}: ${summary.textContent}`);
      picker.open = false;
      summary.focus();
    });
    return picker;
  }

  filterMappingPosts(search, select, noResults) {
    const query = normalizeSearchText(search.value.trim());
    let matches = 0;
    for (const option of select.options) {
      option.hidden = Boolean(query) && (!option.value || !normalizeSearchText(option.textContent).includes(query));
      if (option.value && !option.hidden) matches++;
    }
    for (const group of select.querySelectorAll("optgroup")) {
      group.hidden = [...group.querySelectorAll("option")].every(option => option.hidden);
    }
    noResults.hidden = !query || matches > 0;
  }

  async saveMapping(post, categoryIds) {
    try {
      const response = await this.fetchForAccount(`/api/annual-budgets/posts/${post.id}/categories`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ categoryIds })
      });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d’enregistrer le rapprochement.");
      this.setMappingFeedback("Rapprochement enregistré.");
    } catch (exception) {
      this.setMappingFeedback(exception.message, true);
    }
    await this.loadMapping();
    if (this.annualBudget) await this.loadAnnualBudgetMonth();
  }

  async handleAnnualBudgetAction(event) {
    const copyButton = event.target.closest("[data-copy-forward]");
    if (copyButton) {
      await this.copyBudgetAmountForward(copyButton);
      return;
    }

    const button = event.target.closest("[data-delete-post]");
    if (!button) return;
    const row = button.closest("[data-post-id]");
    const post = this.annualBudget?.posts.find(item => item.id === row?.dataset.postId);
    if (!post || !window.confirm(`Supprimer « ${post.name} » ? Attention : le poste sera supprimé pour toutes les années, avec tous ses montants budgétés et ses rapprochements de catégories. Cette action est irréversible.`)) return;
    button.disabled = true;
    try {
      const response = await this.fetchForAccount(`/api/annual-budgets/posts/${post.id}`, { method: "DELETE" });
      if (!response.ok) {
        const result = await response.json();
        throw new Error(result.detail ?? result.title ?? "Impossible de supprimer le poste.");
      }
      await Promise.all([this.loadAnnualBudget(), this.loadMapping()]);
      this.setAnnualBudgetFeedback(`Poste « ${post.name} » supprimé.`);
    } catch (exception) {
      this.setAnnualBudgetFeedback(exception.message, true);
      button.disabled = false;
    }
  }

  handleBudgetPostDragStart(event) {
    const handle = event.target.closest("[data-move-post]");
    const row = handle?.closest("[data-post-id]");
    if (!row || !event.dataTransfer) return;
    this.draggedBudgetPostId = row.dataset.postId;
    row.classList.add("budget-post-dragging");
    event.dataTransfer.effectAllowed = "move";
    event.dataTransfer.setData("text/plain", row.dataset.postId);
  }

  handleBudgetPostDragOver(event) {
    const target = event.target.closest("tr[data-post-id]");
    const dragged = this.draggedBudgetPostId
      ? this.shadowRoot.querySelector(`[data-post-id="${this.draggedBudgetPostId}"]`)
      : null;
    if (!dragged || !target || target === dragged || target.dataset.orderGroup !== dragged.dataset.orderGroup) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = "move";
    this.shadowRoot.querySelectorAll(".budget-post-drop-target").forEach(row => row.classList.remove("budget-post-drop-target"));
    target.classList.add("budget-post-drop-target");
  }

  handleBudgetPostDragLeave(event) {
    const row = event.target.closest("tr[data-post-id]");
    if (row && !row.contains(event.relatedTarget)) row.classList.remove("budget-post-drop-target");
  }

  async handleBudgetPostDrop(event) {
    const target = event.target.closest("tr[data-post-id]");
    const sourceId = this.draggedBudgetPostId;
    const source = sourceId
      ? this.shadowRoot.querySelector(`[data-post-id="${sourceId}"]`)
      : null;
    if (!source || !target || source === target || source.dataset.orderGroup !== target.dataset.orderGroup) return;
    event.preventDefault();
    const groupRows = [...this.shadowRoot.querySelectorAll(`tr[data-order-group="${source.dataset.orderGroup}"]`)];
    const postIds = groupRows.map(row => row.dataset.postId);
    const sourceIndex = postIds.indexOf(sourceId);
    let targetIndex = postIds.indexOf(target.dataset.postId);
    const bounds = target.getBoundingClientRect();
    if (event.clientY > bounds.top + bounds.height / 2) targetIndex++;
    postIds.splice(sourceIndex, 1);
    if (sourceIndex < targetIndex) targetIndex--;
    postIds.splice(targetIndex, 0, sourceId);
    await this.persistBudgetPostOrder(source, postIds);
  }

  handleBudgetPostMoveKeydown(event) {
    const handle = event.target.closest("[data-move-post]");
    const row = handle?.closest("[data-post-id]");
    if (!row || !["ArrowUp", "ArrowDown"].includes(event.key)) return;
    const groupRows = [...this.shadowRoot.querySelectorAll(`tr[data-order-group="${row.dataset.orderGroup}"]`)];
    const postIds = groupRows.map(item => item.dataset.postId);
    const index = postIds.indexOf(row.dataset.postId);
    const targetIndex = index + (event.key === "ArrowUp" ? -1 : 1);
    if (targetIndex < 0 || targetIndex >= postIds.length) return;
    event.preventDefault();
    [postIds[index], postIds[targetIndex]] = [postIds[targetIndex], postIds[index]];
    this.persistBudgetPostOrder(row, postIds, row.dataset.postId);
  }

  clearBudgetPostDragState() {
    this.draggedBudgetPostId = null;
    this.shadowRoot.querySelectorAll(".budget-post-dragging, .budget-post-drop-target").forEach(row => {
      row.classList.remove("budget-post-dragging", "budget-post-drop-target");
    });
  }

  async persistBudgetPostOrder(row, postIds, focusPostId = null) {
    const type = row.dataset.orderType;
    const expenseKind = row.dataset.orderExpenseKind || null;
    try {
      const response = await this.fetchForAccount(`/api/annual-budgets/posts/order`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ type, expenseKind, postIds })
      });
      if (!response.ok) {
        const result = await response.json();
        throw new Error(result.detail ?? result.title ?? "Impossible d’enregistrer l’ordre des postes.");
      }
      this.clearBudgetPostDragState();
      await this.loadAnnualBudget();
      if (focusPostId) {
        this.shadowRoot.querySelector(`[data-post-id="${focusPostId}"] [data-move-post]`)?.focus();
      }
      this.setAnnualBudgetFeedback("Ordre des postes enregistré.");
    } catch (exception) {
      this.clearBudgetPostDragState();
      this.setAnnualBudgetFeedback(exception.message, true);
      await this.loadAnnualBudget();
    }
  }

  async copyBudgetAmountForward(button) {
    const row = button.closest("[data-post-id]");
    const post = this.annualBudget?.posts.find(item => item.id === row?.dataset.postId);
    if (!post) return;
    const inputs = [...row.querySelectorAll("[data-month-amount]")];
    const sourceMonth = button.dataset.month ?? row.dataset.sourceMonth;
    const source = inputs.find(input => input.dataset.month === sourceMonth && input.value !== "")
      ?? inputs.find(input => input.value !== "");
    if (!source) {
      this.setAnnualBudgetFeedback("Saisissez d’abord un montant à recopier.", true);
      return;
    }
    if (source.dataset.month === "12") {
      this.setAnnualBudgetFeedback("Décembre est le dernier mois : il n’y a rien à recopier.", true);
      return;
    }

    button.disabled = true;
    try {
      const base = `/api/annual-budgets/${this.annualBudget.year}/posts/${post.id}/months/${source.dataset.month}`;
      const saved = await this.fetchForAccount(base, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ amount: Number(source.value) })
      });
      if (!saved.ok) throw new Error((await saved.json()).detail ?? "Impossible d’enregistrer le montant à recopier.");
      const response = await this.fetchForAccount(`${base}/copy-forward`, { method: "POST" });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible de recopier le montant.");
      await this.loadAnnualBudget();
      const monthName = new Intl.DateTimeFormat("fr-FR", { month: "long" })
        .format(new Date(this.annualBudget.year, Number(source.dataset.month) - 1, 1));
      this.setAnnualBudgetFeedback(`Montant de ${monthName} recopié sur les mois suivants pour « ${post.name} ».`);
    } catch (exception) {
      this.setAnnualBudgetFeedback(exception.message, true);
      button.disabled = false;
    }
  }

  setAnnualBudgetFeedback(message, isError = false) {
    const feedback = this.shadowRoot.querySelector("#annual-budget-feedback");
    feedback.textContent = message;
    feedback.className = `feedback${isError ? " error" : ""}`;
    feedback.hidden = !message;
  }

  async loadTransactions() {
    const error = this.shadowRoot.querySelector("#transactions-error");
    const requestId = ++this.transactionsRequestId;
    this.transactionLoading = true;
    this.transactionLoadError = "";
    if (this.transactionDetailId) this.renderTransactionDetail();
    try {
      const response = await this.apiFetch("/api/transactions");
      if (!response.ok) throw new Error("Impossible de charger les opérations.");
      const transactions = await response.json();
      if (requestId !== this.transactionsRequestId) return false;
      this.transactions = transactions;
      this.transactionsLoaded = true;
      this.transactionLoading = false;
      error.hidden = true;
      this.renderTransactionFilterOptions();
      this.renderTransactions();
      if (this.transactionDetailId) this.renderTransactionDetail();
      this.renderBalanceForm();
      return true;
    } catch (exception) {
      if (requestId !== this.transactionsRequestId) return false;
      this.transactionLoading = false;
      this.transactionLoadError = exception.message;
      if (this.transactionDetailId) this.renderTransactionDetail();
      error.textContent = exception.message;
      error.hidden = false;
      this.shadowRoot.querySelector("#transaction-count").textContent = "indisponible";
      return false;
    }
  }

  renderTransactionFilterOptions() {
    const select = this.shadowRoot.querySelector("#transactions-category");
    const selected = select.value;
    const choices = new Map();
    for (const transaction of this.transactions) {
      choices.set(transaction.categoryId ?? "none", transaction.categoryName ?? "Non catégorisé");
    }
    select.replaceChildren(this.option("", "Toutes les catégories"));
    for (const [id, name] of [...choices].sort((a, b) => a[1].localeCompare(b[1], "fr"))) {
      select.append(this.option(id, name));
    }
    if ([...select.options].some(option => option.value === selected)) select.value = selected;
    if (![...select.options].some(option => option.value === this.transactionFilters.category)) {
      this.transactionFilters.category = "";
    }
  }

  renderTransactions() {
    const { year, month, category } = this.transactionFilters;
    const filtered = this.transactions.filter(transaction => {
      const [transactionYear, transactionMonth] = transaction.date.split("-");
      return (!year || Number(transactionYear) === Number(year))
        && transaction.accountId === this.selectedAccountId
        && (!month || Number(transactionMonth) === Number(month))
        && (!category || (transaction.categoryId ?? "none") === category);
    });
    const size = Number(this.shadowRoot.querySelector("#transactions-page-size").value);
    const pages = Math.max(1, Math.ceil(filtered.length / size));
    this.transactionPage = Math.max(1, Math.min(this.transactionPage, pages));
    const start = (this.transactionPage - 1) * size;
    const body = this.shadowRoot.querySelector("#transactions-body");
    body.replaceChildren();
    for (const transaction of filtered.slice(start, start + size)) {
      const row = this.transactionRow(transaction);
      row.insertBefore(this.cell(transaction.categoryName ?? "Non catégorisé"), row.children[3]);
      row.append(this.transactionOpenCell(transaction));
      body.append(row);
    }
    this.shadowRoot.querySelector("#transaction-count").textContent =
      `${filtered.length} opération${filtered.length === 1 ? "" : "s"}`;
    this.shadowRoot.querySelector("#transactions-empty").hidden = filtered.length > 0;
    this.shadowRoot.querySelector("#transactions-page-info").textContent = filtered.length
      ? `${start + 1}–${Math.min(start + size, filtered.length)} sur ${filtered.length} · Page ${this.transactionPage} / ${pages}`
      : "Page 0 / 0";
    this.shadowRoot.querySelector("#transactions-prev").disabled = this.transactionPage <= 1;
    this.shadowRoot.querySelector("#transactions-next").disabled = this.transactionPage >= pages;
  }

  openTransaction(id) {
    this.transactionReturnPage = this.currentPage;
    window.location.hash = `transactions/${id}`;
  }

  renderTransactionDetail() {
    const feedback = this.shadowRoot.querySelector("#transaction-detail-feedback");
    const form = this.shadowRoot.querySelector("#transaction-detail-form");
    const values = this.shadowRoot.querySelector("#transaction-detail-values");
    const summary = this.shadowRoot.querySelector("#transaction-detail-summary");
    const back = this.shadowRoot.querySelector("#transaction-return");
    const labels = {
      transactions: "← Retour aux opérations",
      summary: "← Retour aux synthèses",
      monthly: "← Retour à prévu vs réalisé",
      mapping: "← Retour au rapprochement",
      import: "← Retour à l’import CSV"
    };
    back.textContent = labels[this.transactionReturnPage] ?? labels.transactions;
    form.hidden = true;
    values.replaceChildren();
    summary.textContent = "";
    const error = this.transactionLoadError || this.transactionCategoryLoadError;
    if (error || this.transactionLoading || !this.transactionsLoaded || !this.categoriesLoaded) {
      feedback.className = `feedback${error ? " error" : ""}`;
      feedback.textContent = error || "Chargement de l’opération…";
      feedback.hidden = false;
      return;
    }

    const transaction = this.transactions.find(item => item.id.toLowerCase() === this.transactionDetailId.toLowerCase());
    if (!transaction) {
      feedback.className = "feedback error";
      feedback.textContent = "Cette opération est introuvable.";
      feedback.hidden = false;
      return;
    }

    const select = this.shadowRoot.querySelector("#transaction-detail-category");
    summary.textContent = `${this.formatDate(transaction.date)} · ${transaction.details || transaction.label} · ${transaction.accountName ?? transaction.accountLabel ?? "Compte inconnu"} · ${this.formatAmount(transaction.amount, transaction.type)}`;
    select.replaceChildren(this.option("", "Non catégorisé"));
    select.options[0].disabled = Boolean(transaction.categoryId);
    for (const category of this.categories.filter(item => item.isActive)) {
      select.append(this.option(category.id, category.name));
    }
    if (transaction.categoryId && ![...select.options].some(option => option.value === transaction.categoryId)) {
      const current = this.option(transaction.categoryId, `${transaction.categoryName ?? "Catégorie"} (désactivée)`);
      current.disabled = true;
      select.append(current);
    }
    select.value = transaction.categoryId ?? "";
    this.shadowRoot.querySelector("#transaction-detail-description").value = transaction.budgetDescription ?? "";
    this.shadowRoot.querySelector("#transaction-detail-month").value = String(transaction.budgetMonth);
    this.shadowRoot.querySelector("#transaction-detail-year").value = transaction.budgetYear;
    this.updateTransactionDetailPost();
    values.append(this.transactionTechnicalDetails(transaction));
    form.hidden = false;
    const canWrite = this.canWriteAccount(transaction.accountId);
    for (const control of form.querySelectorAll("input, select, button")) control.disabled = !canWrite;
    feedback.hidden = true;
  }

  updateTransactionDetailPost() {
    const transaction = this.transactions.find(item => item.id.toLowerCase() === this.transactionDetailId?.toLowerCase());
    if (!transaction) return;
    const post = this.mappingPosts.find(item => item.id === transaction.budgetPostId);
    this.shadowRoot.querySelector("#transaction-detail-post").textContent =
      post?.name ?? transaction.budgetPostId ?? "À rapprocher";
    this.shadowRoot.querySelector("#transaction-detail-open-mapping").hidden = Boolean(transaction.budgetPostId);
  }

  async openTransactionMapping(transaction, feedback, confirmChanges = false) {
    const showError = message => {
      feedback.className = "feedback error";
      feedback.textContent = message;
      feedback.hidden = false;
    };
    if (transaction.accountId !== this.selectedAccountId) {
      showError("Sélectionnez le compte de cette opération avant de la rapprocher.");
      return;
    }
    if (!transaction.categoryId) {
      showError(confirmChanges
        ? "Choisissez et enregistrez d’abord une catégorie pour cette opération."
        : "Ouvrez l’opération, puis choisissez et enregistrez d’abord une catégorie.");
      return;
    }
    if (confirmChanges) {
      const form = this.shadowRoot.querySelector("#transaction-detail-form");
      const changed = form.querySelector("#transaction-detail-category").value !== transaction.categoryId
        || form.querySelector("#transaction-detail-description").value !== (transaction.budgetDescription ?? "")
        || Number(form.querySelector("#transaction-detail-month").value) !== transaction.budgetMonth
        || Number(form.querySelector("#transaction-detail-year").value) !== transaction.budgetYear;
      if (changed && !window.confirm("Les modifications de cette opération ne sont pas enregistrées. Aller au rapprochement sans les enregistrer ?")) return;
    }

    window.history.pushState(null, "", "#mapping");
    this.showPage("mapping");
    this.setMappingFeedback("");
    if (!await this.loadMapping() || this.currentPage !== "mapping") return;
    const orphan = [...this.shadowRoot.querySelectorAll(".mapping-orphan")]
      .find(row => row.dataset.categoryId === transaction.categoryId);
    const multiSection = [...this.shadowRoot.querySelectorAll(".mapping-multi-section")]
      .find(section => section.dataset.categoryId === transaction.categoryId);
    const multiTransaction = multiSection && [...multiSection.querySelectorAll(".mapping-multi-transaction")]
      .find(row => row.dataset.transactionId === transaction.id);
    const mappedCategory = [...this.shadowRoot.querySelectorAll(".mapping-pill")]
      .find(pill => pill.dataset.categoryId === transaction.categoryId);
    const target = orphan ?? multiTransaction ?? mappedCategory;
    if (!target) {
      this.setMappingFeedback("Cette catégorie ou opération n’est plus à rapprocher. Actualisez les données de l’opération.", true);
      return;
    }
    target.scrollIntoView({ block: "center" });
    if (target === mappedCategory) {
      this.setMappingFeedback("Cette catégorie est déjà rattachée à un poste. Vérifiez que le poste correspond au type de l’opération.", true);
    }
    target.querySelector(target === mappedCategory ? "button" : ".mapping-post-picker summary").focus({ preventScroll: true });
  }

  async saveTransactionDetails(event) {
    event.preventDefault();
    const button = this.shadowRoot.querySelector("#transaction-detail-save");
    const mappingButton = this.shadowRoot.querySelector("#transaction-detail-open-mapping");
    const feedback = this.shadowRoot.querySelector("#transaction-detail-feedback");
    const id = this.transactionDetailId;
    const category = this.shadowRoot.querySelector("#transaction-detail-category");
    const description = this.shadowRoot.querySelector("#transaction-detail-description");
    const month = this.shadowRoot.querySelector("#transaction-detail-month");
    const year = this.shadowRoot.querySelector("#transaction-detail-year");
    const payload = {
      categoryId: category.value || null,
      description: description.value,
      budgetMonth: Number(month.value),
      budgetYear: Number(year.value)
    };
    button.disabled = true;
    mappingButton.disabled = true;
    category.disabled = true;
    description.disabled = true;
    month.disabled = true;
    year.disabled = true;
    feedback.hidden = true;
    try {
      const response = await this.apiFetch(`/api/transactions/${id}/details`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      });
      if (!response.ok) {
        const problem = response.headers.get("content-type")?.includes("json") ? await response.json() : null;
        throw new Error(problem?.detail ?? problem?.title ?? "Impossible d’enregistrer l’opération.");
      }
      if (!await this.loadTransactions()) {
        throw new Error("Opération enregistrée, mais impossible de recharger ses données.");
      }
      await Promise.all([this.loadSummary(), this.loadMapping(), this.loadAnnualBudgetMonth()]);
      if (this.transactionDetailId === id) {
        feedback.className = "feedback success";
        feedback.textContent = "Opération enregistrée.";
        feedback.hidden = false;
      }
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
    } finally {
      button.disabled = false;
      mappingButton.disabled = false;
      category.disabled = false;
      description.disabled = false;
      month.disabled = false;
      year.disabled = false;
    }
  }

  transactionTechnicalDetails(transaction) {
    const details = document.createElement("details");
    details.className = "transaction-details";
    const summary = document.createElement("summary");
    summary.textContent = "Détails";
    summary.setAttribute("aria-label", `Détails de l’opération ${transaction.label}`);
    const list = document.createElement("dl");
    for (const [label, value] of [
      ["Identifiant", transaction.id],
      ["Date bancaire", this.formatDate(transaction.date)],
      ["Libellé", transaction.label],
      ["Détail bancaire", transaction.details],
      ["Montant", this.formatAmount(transaction.amount, transaction.type)],
      ["Type", transaction.type === "Expense" || transaction.type === 0 ? "Dépense" : "Revenu"],
      ["Virement interne", transaction.isTransfer ? "Oui" : "Non"],
      ["Compte", transaction.accountName],
      ["Identifiant du compte", transaction.accountId],
      ["Numéro de compte du relevé", transaction.accountNumber],
      ["Libellé de compte du relevé", transaction.accountLabel],
      ["Catégorie", transaction.categoryName],
      ["Identifiant de catégorie", transaction.categoryId],
      ["Identifiant du poste budgétaire", transaction.budgetPostId],
      ["Libellé budgétaire", transaction.budgetDescription],
      ["Source", transaction.source === "Import" ? "Import" : transaction.source === "Manual" ? "Saisie manuelle" : transaction.source],
      ["Empreinte d’import", transaction.importFingerprint],
      ["Occurrence d’import", transaction.importOccurrence],
      ["Créée le", transaction.createdAt ? new Date(transaction.createdAt).toLocaleString("fr-FR") : null],
      ["Modifiée le", transaction.updatedAt ? new Date(transaction.updatedAt).toLocaleString("fr-FR") : null]
    ]) {
      const term = document.createElement("dt");
      term.textContent = label;
      const description = document.createElement("dd");
      description.textContent = value == null || value === "" ? "—" : String(value);
      list.append(term, description);
    }
    details.append(summary, list);
    return details;
  }

  async loadPhase2Data() {
    const feedback = this.shadowRoot.querySelector("#rules-feedback");
    const requestId = ++this.phase2RequestId;
    try {
      const [categoriesResponse, accountsResponse, rulesResponse] = await Promise.all([
        this.fetchCategories(),
        this.apiFetch("/api/accounts"),
        this.apiFetch("/api/category-rules")
      ]);
      if (!accountsResponse.ok) {
        throw new Error("Impossible de charger les catégories, comptes ou associations.");
      }
      const accounts = await accountsResponse.json();
      if (requestId !== this.phase2RequestId) return;
      if (this.authenticationRequired && this.selectedAccountId
        && !accounts.some(account => account.id === this.selectedAccountId)) {
        window.location.reload();
        return;
      }
      if (!categoriesResponse.ok || !rulesResponse.ok) {
        throw new Error("Impossible de charger les catégories, comptes ou associations.");
      }
      const [categories, rules] = await Promise.all([
        categoriesResponse.json(),
        rulesResponse.json()
      ]);
      if (requestId !== this.phase2RequestId) return;
      [this.categories, this.accounts, this.categoryRules] = [categories, accounts, rules];
      this.renderAccountButtons();
      this.categoriesLoaded = true;
      this.transactionCategoryLoadError = "";
      if (this.transactionDetailId) this.renderTransactionDetail();
      this.annualBudgetCategories = this.categories.filter(category => category.isActive);
      this.renderPhase2Data();
      await this.loadMapping();
      await this.loadSummary();
      if (this.annualBudget) {
        this.renderAnnualBudget();
        await this.loadAnnualBudgetMonth();
      }
    } catch (exception) {
      if (requestId !== this.phase2RequestId) return;
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
      if (!this.categoriesLoaded) {
        this.transactionCategoryLoadError = exception.message;
        if (this.transactionDetailId) this.renderTransactionDetail();
      }
    }
  }

  renderBalanceForm() {
    const select = this.shadowRoot.querySelector("#balance-account");
    const selected = select.value;
    select.replaceChildren(this.option("", "Choisir un compte"));
    for (const account of this.accounts.filter(item => item.isActive)) {
      select.append(this.option(account.id, account.name));
    }
    const hasSelection = [...select.options].some(option => option.value === selected);
    select.value = hasSelection ? selected : "";
    this.renderBalanceTransactions(!hasSelection);
    if (hasSelection) this.loadBalance();
  }

  latestAccountTransaction(accountId) {
    return this.transactions
      .filter(item => item.accountId === accountId)
      .reduce((latest, item) => (!latest || item.date >= latest.date ? item : latest), null);
  }

  renderBalanceTransactions(selectLatest = false) {
    const accountId = this.shadowRoot.querySelector("#balance-account").value;
    const transactionSelect = this.shadowRoot.querySelector("#balance-transaction");
    const selected = transactionSelect.value;
    const transactions = this.transactions
      .filter(item => item.accountId === accountId)
      .sort((left, right) => right.date.localeCompare(left.date));
    transactionSelect.replaceChildren(this.option("", "Choisir une opération"));
    for (const transaction of transactions) {
      transactionSelect.append(this.option(
        transaction.id,
        `${this.formatDate(transaction.date)} · ${transaction.label} · ${this.formatSignedCurrency(transaction.type === "Income" ? transaction.amount : -transaction.amount)}`
      ));
    }
    const latest = this.latestAccountTransaction(accountId);
    if (!selectLatest && [...transactionSelect.options].some(option => option.value === selected)) {
      transactionSelect.value = selected;
    } else if (latest) {
      transactionSelect.value = latest.id;
    }
    this.shadowRoot.querySelector("#balance-open-transaction").disabled = !transactionSelect.value;
    this.shadowRoot.querySelector('#balance-form button[type="submit"]').disabled = !this.canWriteAccount(accountId);
  }

  showBalanceFeedback(message, isError) {
    const feedback = this.shadowRoot.querySelector("#balance-feedback");
    feedback.className = `feedback ${isError ? "error" : "success"}`;
    feedback.textContent = message;
    feedback.hidden = false;
  }

  async setBalanceReference(event) {
    event.preventDefault();
    const accountId = this.shadowRoot.querySelector("#balance-account").value;
    try {
      const response = await this.apiFetch(`/api/accounts/${accountId}/balances/reference`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          transactionId: this.shadowRoot.querySelector("#balance-transaction").value,
          balanceAfterTransaction: Number(this.shadowRoot.querySelector("#reference-balance").value)
        })
      });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d’enregistrer le solde.");
      this.showBalanceFeedback("Solde enregistré.", false);
      this.renderBalanceResult(result);
    } catch (exception) {
      this.showBalanceFeedback(exception.message, true);
    }
  }

  async loadBalance() {
    const accountId = this.shadowRoot.querySelector("#balance-account").value;
    if (!accountId) {
      this.shadowRoot.querySelector("#balance-result").textContent = "";
      return;
    }
    try {
      const response = await this.apiFetch(`/api/accounts/${accountId}/balances`);
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible de charger le solde.");
      this.renderBalanceResult(result);
    } catch (exception) {
      this.showBalanceFeedback(exception.message, true);
    }
  }

  renderBalanceResult(result) {
    const output = this.shadowRoot.querySelector("#balance-result");
    output.textContent = result.actualBalance === null
      ? "Aucun solde défini pour ce compte."
      : `Solde constaté : ${this.formatCurrency(result.actualBalance)} (référence du ${this.formatDate(result.referenceDate)} : ${this.formatCurrency(result.referenceBalance)}).`;
  }

  renderPhase2Data() {
    this.renderCategoryOptions(this.shadowRoot.querySelector("#rule-category"));
    this.renderCategoryOptions(this.shadowRoot.querySelector("#summary-category"), "Toutes les catégories");
    const accountSelect = this.shadowRoot.querySelector("#summary-account");
    accountSelect.replaceChildren(this.option("", "Tous les comptes"));
    for (const account of this.accounts.filter(item => item.isActive)) {
      accountSelect.append(this.option(account.id, account.name));
    }
    accountSelect.value = this.selectedAccountId;
    this.renderCategoryRules();
    this.renderCategories();
    this.renderBalanceForm();
  }

  renderCategoryOptions(select, placeholder = "Choisir une catégorie") {
    const selected = select.value;
    select.replaceChildren(this.option("", placeholder));
    for (const category of this.categories.filter(item => item.isActive)) {
      select.append(this.option(category.id, category.name));
    }
    if ([...select.options].some(option => option.value === selected)) select.value = selected;
  }

  option(value, label) {
    const option = document.createElement("option");
    option.value = value;
    option.textContent = label;
    return option;
  }

  renderCategoryRules() {
    this.shadowRoot.querySelector("#rules-count").textContent =
      `${this.categoryRules.length} association${this.categoryRules.length === 1 ? "" : "s"}`;
  }

  renderCategories() {
    const list = this.shadowRoot.querySelector("#category-list");
    list.replaceChildren();
    if (this.categories.length === 0) return;
    const heading = document.createElement("h3");
    heading.textContent = "Catégories et motifs";
    list.append(heading);
    for (const category of this.categories.filter(item => item.isActive)) {
      const group = document.createElement("article");
      group.className = "category-group";
      const row = document.createElement("div");
      row.className = "category-item";
      const name = document.createElement("strong");
      name.textContent = category.name;
      const actions = document.createElement("div");
      actions.className = "rule-actions";
      const edit = this.budgetIconButton({
        label: `Renommer la catégorie ${category.name}`,
        title: "Renommer",
        dataAttribute: "editCategory",
        paths: ["M12 20h9", "M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z"]
      });
      edit.dataset.editCategory = category.id;
      const remove = this.budgetIconButton({
        label: `Désactiver la catégorie ${category.name}`,
        title: "Désactiver",
        dataAttribute: "deleteCategory",
        paths: ["M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z", "M5.6 5.6l12.8 12.8"]
      });
      remove.dataset.deleteCategory = category.id;
      remove.classList.add("danger-button");
      const add = this.budgetIconButton({
        label: `Ajouter un motif à la catégorie ${category.name}`,
        title: "Ajouter un motif",
        dataAttribute: "addRuleToCategory",
        paths: ["M12 5v14", "M5 12h14"]
      });
      add.dataset.addRuleToCategory = category.id;
      if (!this.authenticationRequired || this.accounts.some(account => account.canWrite)) actions.append(edit, remove, add);
      row.append(name, actions);
      group.append(row);
      const rules = this.categoryRules.filter(rule => rule.categoryId === category.id);
      if (rules.length > 0) {
        const patterns = document.createElement("ul");
        patterns.className = "pattern-list";
        for (const rule of rules) patterns.append(this.createRuleItem(rule));
        group.append(patterns);
      }
      list.append(group);
    }
  }

  createRuleItem(rule) {
    const item = document.createElement("li");
    item.className = "pattern-item";
    const text = document.createElement("span");
    text.className = "pattern-text";
    const typeLabel = OPERATION_TYPES[rule.operationType] ?? "Tous les types";
    const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    icon.setAttribute("viewBox", "0 0 24 24");
    icon.setAttribute("class", "pattern-type-icon");
    icon.setAttribute("role", "img");
    icon.setAttribute("aria-label", typeLabel);
    const title = document.createElementNS("http://www.w3.org/2000/svg", "title");
    title.textContent = typeLabel;
    icon.append(title);
    for (const definition of OPERATION_TYPE_ICONS[rule.operationType] ?? OPERATION_TYPE_ICONS.Any) {
      const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
      path.setAttribute("d", definition);
      icon.append(path);
    }
    text.append(icon, rule.pattern);
    const actions = document.createElement("div");
    actions.className = "rule-actions";
    const edit = this.budgetIconButton({
      label: `Modifier le motif ${rule.pattern}`,
      title: "Modifier",
      dataAttribute: "editRule",
      paths: ["M4 20h4l10-10-4-4L4 16z", "M13 7l4 4"]
    });
    edit.dataset.editRule = rule.id;
    const remove = this.budgetIconButton({
      label: `Supprimer le motif ${rule.pattern}`,
      title: "Supprimer",
      dataAttribute: "deleteRule",
      paths: ["M4 7h16", "M10 11v6", "M14 11v6", "M6 7l1 13h10l1-13", "M9 7V4h6v3"]
    });
    remove.dataset.deleteRule = rule.id;
    remove.classList.add("danger-button");
    if (!this.authenticationRequired || this.accounts.some(account => account.canWrite)) actions.append(edit, remove);
    item.append(text, actions);
    return item;
  }

  // Le nom reste exigé et unique côté API ; il est dérivé de la catégorie, du type et du motif.
  buildRuleName(categoryId, pattern, operationType) {
    const category = this.categories.find(item => item.id === categoryId)?.name ?? "";
    const type = OPERATION_TYPES[operationType];
    return [category, type, pattern].filter(Boolean).join(" · ").slice(0, 100);
  }

  async saveCategoryRule(event) {
    event.preventDefault();
    const feedback = this.shadowRoot.querySelector("#rules-feedback");
    const button = this.shadowRoot.querySelector("#rule-submit");
    button.disabled = true;
    try {
      const pattern = this.shadowRoot.querySelector("#rule-pattern").value.trim();
      const operationType = this.shadowRoot.querySelector("#rule-operation-type").value || null;
      const categoryId = this.shadowRoot.querySelector("#rule-category").value;
      const rule = {
        name: this.buildRuleName(categoryId, pattern, operationType),
        pattern,
        operationType,
        categoryId
      };
      const isEditing = Boolean(this.editingRuleId);
      const response = await this.apiFetch(
        isEditing ? `/api/category-rules/${this.editingRuleId}` : "/api/category-rules",
        {
          method: isEditing ? "PUT" : "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(rule)
        }
      );
      const result = response.status === 204 ? null : await response.json();
      if (!response.ok) throw new Error(result?.detail ?? result?.title ?? "Impossible d’enregistrer l’association.");
      feedback.className = "feedback success";
      feedback.textContent = isEditing ? "Association mise à jour." : "Association créée.";
      feedback.hidden = false;
      this.resetRuleForm();
      await this.loadPhase2Data();
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
    } finally {
      button.disabled = false;
    }
  }

  resetRuleForm() {
    this.editingRuleId = null;
    this.shadowRoot.querySelector("#category-rule-form").reset();
    this.shadowRoot.querySelector("#rule-submit").textContent = "Associer";
    this.shadowRoot.querySelector("#rule-cancel").hidden = true;
  }

  async handleRuleAction(event) {
    const addButton = event.target.closest("[data-add-rule-to-category]");
    if (addButton) {
      this.resetRuleForm();
      this.shadowRoot.querySelector("#rule-category").value = addButton.dataset.addRuleToCategory;
      const pattern = this.shadowRoot.querySelector("#rule-pattern");
      this.shadowRoot.querySelector("#category-rule-form").scrollIntoView({ block: "center" });
      pattern.focus();
      return;
    }

    const editButton = event.target.closest("[data-edit-rule]");
    if (editButton) {
      const rule = this.categoryRules.find(item => item.id === editButton.dataset.editRule);
      if (!rule) return;
      this.editingRuleId = rule.id;
      this.shadowRoot.querySelector("#rule-pattern").value = rule.pattern;
      this.shadowRoot.querySelector("#rule-operation-type").value = rule.operationType ?? "";
      this.shadowRoot.querySelector("#rule-category").value = rule.categoryId;
      this.shadowRoot.querySelector("#rule-submit").textContent = "Enregistrer";
      this.shadowRoot.querySelector("#rule-cancel").hidden = false;
      this.shadowRoot.querySelector("#rule-pattern").focus();
      this.shadowRoot.querySelector("#category-rule-form").scrollIntoView({ block: "center" });
      return;
    }

    const deleteButton = event.target.closest("[data-delete-rule]");
    if (!deleteButton) return;
    const feedback = this.shadowRoot.querySelector("#rules-feedback");
    deleteButton.disabled = true;
    try {
      const response = await this.apiFetch(`/api/category-rules/${deleteButton.dataset.deleteRule}`, { method: "DELETE" });
      if (!response.ok) {
        const problem = await response.json();
        throw new Error(problem.detail ?? problem.title ?? "Impossible de supprimer l’association.");
      }
      feedback.className = "feedback success";
      feedback.textContent = "Association supprimée.";
      feedback.hidden = false;
      await this.loadPhase2Data();
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
      deleteButton.disabled = false;
    }
  }

  async createCategory(event) {
    event.preventDefault();
    const feedback = this.shadowRoot.querySelector("#rules-feedback");
    try {
      const isEditing = Boolean(this.editingCategoryId);
      const response = await this.apiFetch(
        isEditing ? `/api/categories/${this.editingCategoryId}` : "/api/categories",
        {
        method: isEditing ? "PUT" : "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name: this.shadowRoot.querySelector("#new-category-name").value.trim() })
        }
      );
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible de créer la catégorie.");
      this.resetCategoryForm();
      feedback.className = "feedback success";
      feedback.textContent = isEditing
        ? `Catégorie renommée « ${result.name} ».`
        : `Catégorie « ${result.name} » créée.`;
      feedback.hidden = false;
      await this.loadPhase2Data();
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
    }
  }

  resetCategoryForm() {
    this.editingCategoryId = null;
    this.shadowRoot.querySelector("#category-form").reset();
    this.shadowRoot.querySelector("#category-submit").textContent = "Ajouter une catégorie";
    this.shadowRoot.querySelector("#category-cancel").hidden = true;
  }

  async handleCategoryAction(event) {
    const editButton = event.target.closest("[data-edit-category]");
    if (editButton) {
      const category = this.categories.find(item => item.id === editButton.dataset.editCategory);
      if (!category) return;
      this.editingCategoryId = category.id;
      this.shadowRoot.querySelector("#new-category-name").value = category.name;
      this.shadowRoot.querySelector("#category-submit").textContent = "Enregistrer";
      this.shadowRoot.querySelector("#category-cancel").hidden = false;
      this.shadowRoot.querySelector("#new-category-name").focus();
      return;
    }

    const deleteButton = event.target.closest("[data-delete-category]");
    if (!deleteButton) return;
    const feedback = this.shadowRoot.querySelector("#rules-feedback");
    deleteButton.disabled = true;
    try {
      const response = await this.apiFetch(`/api/categories/${deleteButton.dataset.deleteCategory}`, { method: "DELETE" });
      if (!response.ok) {
        const problem = await response.json();
        throw new Error(problem.detail ?? problem.title ?? "Impossible de supprimer la catégorie.");
      }
      feedback.className = "feedback success";
      feedback.textContent = "Catégorie supprimée.";
      feedback.hidden = false;
      await this.loadPhase2Data();
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
      deleteButton.disabled = false;
    }
  }

  async loadSummary() {
    const error = this.shadowRoot.querySelector("#summary-error");
    const results = this.shadowRoot.querySelector("#summary-results");
    const year = this.shadowRoot.querySelector("#summary-year").value;
    const month = this.shadowRoot.querySelector("#summary-month").value;
    const accountId = this.selectedAccountId;
    const categoryId = this.shadowRoot.querySelector("#summary-category").value;
    const query = new URLSearchParams({ year });
    if (month) query.set("month", month);
    if (accountId) query.set("accountId", accountId);
    if (categoryId) query.set("categoryId", categoryId);
    error.hidden = true;
    const requestId = ++this.summaryRequestId;
    try {
      if (!accountId) throw new Error("Sélectionnez un compte pour afficher la synthèse.");
      const response = await this.apiFetch(`/api/transactions/summary?${query}`);
      const summary = await response.json();
      if (!response.ok) throw new Error(summary.detail ?? summary.title ?? "Impossible de charger la synthèse.");
      if (requestId !== this.summaryRequestId) return;
      this.summary = summary;
      this.renderSummary(summary);
      results.hidden = false;
    } catch (exception) {
      if (requestId !== this.summaryRequestId) return;
      error.textContent = exception.message;
      error.hidden = false;
      results.hidden = true;
    }
  }

  renderSummary(summary) {
    this.shadowRoot.querySelector("#summary-count").textContent =
      `${summary.transactionCount} opération${summary.transactionCount === 1 ? "" : "s"}`;
    const period = summary.month
      ? `${new Intl.DateTimeFormat("fr-FR", { month: "long" }).format(new Date(summary.year, summary.month - 1, 1))} ${summary.year}`
      : `Année ${summary.year}`;
    this.shadowRoot.querySelector("#summary-period").textContent = period;
    const totals = this.shadowRoot.querySelector("#summary-totals");
    totals.replaceChildren();
    for (const [label, amount, descriptor, style] of [
      ["Revenus", summary.incomeTotal, "Total des entrées", "income"],
      ["Dépenses", summary.expenseTotal, "Total des sorties", "expense"],
      ["Solde net", summary.netTotal, "Revenus moins dépenses", "net"]
    ]) {
      const card = document.createElement("div");
      const sentiment = style === "net" && amount < 0 ? "negative" : "positive";
      card.className = `summary-total ${style} ${sentiment}`;
      const title = document.createElement("span");
      title.textContent = label;
      const value = document.createElement("strong");
      value.textContent = this.formatCurrency(amount);
      const note = document.createElement("small");
      note.textContent = descriptor;
      card.append(title, value, note);
      totals.append(card);
    }

    const body = this.shadowRoot.querySelector("#summary-categories");
    body.replaceChildren();
    if (summary.categories.length === 0) {
      const row = document.createElement("tr");
      const emptyCell = document.createElement("td");
      emptyCell.colSpan = 5;
      emptyCell.className = "summary-empty";
      emptyCell.textContent = "Aucune opération pour cette période et ces filtres.";
      row.append(emptyCell);
      body.append(row);
    }
    const sort = this.summarySort ?? null;
    for (const header of this.shadowRoot.querySelectorAll(".summary-table th[data-sort-key]")) {
      const direction = sort?.key === header.dataset.sortKey ? sort.direction : null;
      header.querySelector(".sort-caret").textContent = { asc: "▲", desc: "▼" }[direction] ?? "⇅";
      header.setAttribute("aria-sort", { asc: "ascending", desc: "descending" }[direction] ?? "none");
    }
    const compare = {
      name: (first, second) => first.categoryName.localeCompare(second.categoryName, "fr", { sensitivity: "base" }),
      net: (first, second) => first.netTotal - second.netTotal
    };
    const categories = sort
      ? [...summary.categories].sort((first, second) => compare[sort.key](first, second) * (sort.direction === "asc" ? 1 : -1))
      : summary.categories;
    let hasOpenedCategory = false;
    categories.forEach((category, index) => {
      const row = document.createElement("tr");
      row.append(
        this.cell(category.categoryName, "summary-category-name"),
        this.cell(this.formatCurrency(category.incomeTotal), "amount"),
        this.cell(this.formatCurrency(category.expenseTotal), "amount"),
        this.cell(this.formatCurrency(category.netTotal), "amount")
      );
      const actionCell = document.createElement("td");
      const detailsButton = document.createElement("button");
      detailsButton.type = "button";
      detailsButton.className = "text-button summary-accordion-button";
      detailsButton.dataset.summaryCategory = index;
      const isExpanded = Boolean(this.hasOpenedSummaryCategory
        && (category.categoryId ?? null) === this.openedSummaryCategoryId);
      detailsButton.setAttribute("aria-expanded", String(isExpanded));
      if (isExpanded) detailsButton.setAttribute("aria-controls", `summary-category-details-${index}`);
      detailsButton.textContent = "Opérations";
      const caret = document.createElement("span");
      caret.className = "summary-accordion-caret";
      caret.setAttribute("aria-hidden", "true");
      caret.textContent = "⌄";
      detailsButton.append(caret);
      actionCell.append(detailsButton);
      row.append(actionCell);
      body.append(row);
      if (isExpanded) {
        body.append(this.renderSummaryDetails(category, index));
        hasOpenedCategory = true;
      }
    });
    if (this.hasOpenedSummaryCategory && !hasOpenedCategory) {
      this.hasOpenedSummaryCategory = false;
      this.openedSummaryCategoryId = undefined;
    }
    body.onclick = event => {
      const button = event.target.closest("[data-summary-category]");
      if (!button) return;
      const category = categories[Number(button.dataset.summaryCategory)];
      const categoryId = category.categoryId ?? null;
      if (this.hasOpenedSummaryCategory && this.openedSummaryCategoryId === categoryId) {
        this.hasOpenedSummaryCategory = false;
        this.openedSummaryCategoryId = undefined;
      } else {
        this.hasOpenedSummaryCategory = true;
        this.openedSummaryCategoryId = categoryId;
      }
      this.renderSummary(this.summary);
    };
  }

  renderSummaryDetails(category, index) {
    const row = document.createElement("tr");
    row.className = "summary-operations-row";
    const cell = document.createElement("td");
    cell.colSpan = 5;
    const details = document.createElement("div");
    details.className = "summary-operations";
    details.id = `summary-category-details-${index}`;
    details.setAttribute("role", "region");
    details.setAttribute("aria-label", `Opérations de la catégorie ${category.categoryName}`);
    const title = document.createElement("h3");
    title.textContent = `${category.categoryName} · ${category.transactions.length} opération${category.transactions.length === 1 ? "" : "s"}`;
    const table = document.createElement("table");
    table.className = "summary-operations-table";
    const head = document.createElement("thead");
    const headerRow = document.createElement("tr");
    for (const label of ["Date", "Opération", "Compte", "Type", "Montant", ""]) {
      const th = document.createElement("th");
      th.textContent = label;
      headerRow.append(th);
    }
    head.append(headerRow);
    const body = document.createElement("tbody");
    for (const transaction of category.transactions) {
      body.append(this.transactionRow(transaction, this.transactionOpenCell(transaction)));
    }
    table.append(head, body);
    details.append(title, table);
    cell.append(details);
    row.append(cell);
    return row;
  }

  async loadImportSettings() {
    const feedback = this.shadowRoot.querySelector("#import-source-feedback");
    try {
      const response = await this.apiFetch("/api/import-settings");
      const settings = await response.json();
      if (!response.ok) throw new Error(settings.detail ?? settings.title ?? "Impossible de charger les paramètres d’import.");
      this.importSettings = settings;
      this.shadowRoot.querySelector("#import-bank-identifier").value = settings.bankIdentifier;
      this.shadowRoot.querySelector("#import-source-url").value = settings.bankUrl;
      for (const id of ["import-bank-identifier", "import-source-url", "import-source-go"]) {
        this.shadowRoot.querySelector(`#${id}`).disabled = false;
      }
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = `${exception.message} Rechargez la page pour réessayer.`;
      feedback.hidden = false;
    }
  }

  saveImportSettings(input) {
    const value = input.value;
    if (!input.checkValidity()) {
      this.importSettingsErrors[input.name] = input.validationMessage;
      this.showImportSettingsFeedback();
      return;
    }

    this.importSettingsSave = this.importSettingsSave.then(async () => {
      try {
        if (value !== this.importSettings[input.name]) {
          const response = await this.apiFetch("/api/import-settings", {
            method: "PUT",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ ...this.importSettings, [input.name]: value })
          });
          const settings = await response.json();
          if (!response.ok) throw new Error(settings.detail ?? settings.title ?? "Impossible d’enregistrer les paramètres d’import.");

          this.importSettings = settings;
          if (input.value === value) input.value = settings[input.name];
        }
        if (input.value === value || input.value === this.importSettings[input.name]) {
          delete this.importSettingsErrors[input.name];
        }
        this.showImportSettingsFeedback();
      } catch (exception) {
        this.importSettingsErrors[input.name] = exception.message;
        this.showImportSettingsFeedback();
      }
    });
  }

  showImportSettingsFeedback() {
    const feedback = this.shadowRoot.querySelector("#import-source-feedback");
    const errors = Object.entries(this.importSettingsErrors).map(([field, message]) =>
      `${field === "bankIdentifier" ? "Mon identifiant" : "Adresse de la banque"} : ${message}`);
    feedback.className = `feedback ${errors.length ? "error" : "success"}`;
    feedback.textContent = errors.length ? errors.join(" ") : "Paramètres enregistrés.";
    feedback.hidden = false;
  }

  async previewFile(event) {
    event.preventDefault();
    if (!this.selectedFile) return;

    await this.requestPreview(this.selectedFile);
  }

  async requestPreview(file) {
    if (this.phase2DataPromise) await this.phase2DataPromise;
    const button = this.shadowRoot.querySelector("#preview-button");
    const feedback = this.shadowRoot.querySelector("#import-feedback");
    button.disabled = true;
    button.textContent = "Analyse en cours…";
    feedback.hidden = true;
    this.shadowRoot.querySelector("#preview-panel").hidden = true;

    try {
      const formData = new FormData();
      formData.append("file", file);
      const accountMappings = this.getAccountMappings();
      if (Object.keys(accountMappings).length > 0) {
        formData.append("accountMappings", JSON.stringify(accountMappings));
      }
      const response = await this.apiFetch("/api/imports/preview", { method: "POST", body: formData });
      const result = await response.json();
      if (!response.ok) throw new Error(result.error ?? "L'analyse du fichier a échoué.");
      this.renderPreview(result);
      feedback.className = "feedback success";
      feedback.textContent = "Aperçu prêt. Vérifiez les lignes et associez les comptes inconnus avant validation.";
      feedback.hidden = false;
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
    } finally {
      button.disabled = false;
      button.textContent = "Analyser le fichier";
    }
  }

  renderPreview(preview) {
    this.preview = preview;
    const panel = this.shadowRoot.querySelector("#preview-panel");
    const body = this.shadowRoot.querySelector("#preview-body");
    body.replaceChildren();
    for (const transaction of preview.transactions) body.append(this.previewRow(transaction));

    this.updatePreviewVisibility();
    const duplicateCount = preview.transactions.filter(transaction => transaction.isDuplicate).length;
    this.shadowRoot.querySelector("#preview-summary").textContent = `${preview.errors.length} erreur${preview.errors.length === 1 ? "" : "s"} · ${duplicateCount} doublon${duplicateCount === 1 ? "" : "s"} détecté${duplicateCount === 1 ? "" : "s"}. Vous pouvez exclure une ligne ou corriger sa catégorie et son montant avant l'import.`;
    this.renderAccountSetup(preview.unmappedAccounts);
    const commitButton = this.shadowRoot.querySelector("#commit-button");
    commitButton.disabled = preview.transactions.length === 0 || preview.unmappedAccounts.length > 0;
    const errors = this.shadowRoot.querySelector("#preview-errors");
    errors.replaceChildren();
    errors.hidden = preview.errors.length === 0;
    if (preview.errors.length > 0) {
      const title = document.createElement("strong");
      title.textContent = "Lignes à corriger";
      const list = document.createElement("ul");
      for (const error of preview.errors) {
        const item = document.createElement("li");
        item.textContent = `Ligne ${error.rowNumber} : ${error.message}`;
        list.append(item);
      }
      errors.append(title, list);
    }
    panel.hidden = false;
    panel.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  updatePreviewVisibility() {
    const hideDuplicates = this.shadowRoot.querySelector("#hide-duplicates").checked;
    const hideCategorized = this.shadowRoot.querySelector("#hide-categorized").checked;
    const rows = [...this.shadowRoot.querySelectorAll("#preview-body tr")];
    let visibleCount = 0;
    for (const row of rows) {
      const categorySelect = row.querySelector("[data-category]");
      const newCategoryInput = row.querySelector("[data-new-category]");
      const categoryName = newCategoryInput.hidden ? categorySelect.value : newCategoryInput.value.trim();
      const categorySummary = row.querySelector("[data-category-summary]");
      categorySummary.textContent = categorySelect.selectedOptions[0]?.textContent ?? "Non catégorisé";
      categorySummary.setAttribute("aria-label", `Catégorie de l'opération, ligne ${row.dataset.rowNumber} : ${categorySummary.textContent}`);
      row.querySelector(".category-picker").dataset.unassigned = String(!categorySelect.value);
      const searchLink = row.querySelector("[data-beneficiary-search]");
      if (searchLink) searchLink.hidden = Boolean(categoryName);
      row.hidden = (hideDuplicates && row.classList.contains("duplicate-row"))
        || (hideCategorized && Boolean(categoryName) && !row.contains(this.shadowRoot.activeElement));
      if (!row.hidden) visibleCount++;
    }

    const total = rows.length;
    const totalLabel = `${total} ligne${total === 1 ? "" : "s"} valide${total === 1 ? "" : "s"}`;
    const visibleLabel = `${visibleCount} ligne${visibleCount === 1 ? "" : "s"} affichée${visibleCount === 1 ? "" : "s"}`;
    this.shadowRoot.querySelector("#preview-count").textContent = hideDuplicates || hideCategorized
      ? `${visibleLabel} sur ${totalLabel}`
      : totalLabel;
  }

  renderAccountSetup(accounts) {
    const container = this.shadowRoot.querySelector("#account-setup");
    container.replaceChildren();
    container.hidden = accounts.length === 0;
    if (accounts.length === 0) return;

    const title = document.createElement("h3");
    title.textContent = "Associer les comptes du relevé";
    const description = document.createElement("p");
    description.textContent = "Chaque numéro SG doit être associé une seule fois avant l'import.";
    container.append(title, description);

    for (const account of accounts) {
      const row = document.createElement("div");
      row.className = "account-map";
      row.dataset.accountNumber = account.accountNumber;

      const bank = document.createElement("div");
      bank.className = "account-map-source";
      const bankLabel = document.createElement("strong");
      bankLabel.textContent = account.bankLabel;
      const bankNumber = document.createElement("span");
      bankNumber.textContent = account.accountNumber;
      bank.append(bankLabel, bankNumber);

      const nameLabel = document.createElement("label");
      nameLabel.textContent = "Nom dans Konta";
      const name = document.createElement("input");
      name.required = true;
      name.maxLength = 100;
      name.value = account.bankLabel;
      name.dataset.accountName = "";
      nameLabel.append(name);

      const kindLabel = document.createElement("label");
      kindLabel.textContent = "Type";
      const kind = document.createElement("select");
      kind.dataset.accountKind = "";
      for (const [value, label] of [["Current", "Compte courant"], ["Savings", "Épargne"], ["Other", "Autre"]]) {
        const option = document.createElement("option");
        option.value = value;
        option.textContent = label;
        kind.append(option);
      }
      kindLabel.append(kind);

      const createButton = document.createElement("button");
      createButton.type = "button";
      createButton.textContent = "Associer ce compte";
      createButton.dataset.createAccount = "";
      row.append(bank, nameLabel, kindLabel, createButton);
      container.append(row);
    }
  }

  async handlePreviewAction(event) {
    const createButton = event.target.closest("[data-create-account]");
    if (createButton) {
      const row = createButton.closest(".account-map");
      const name = row.querySelector("[data-account-name]").value.trim();
      if (!name) return;
      createButton.disabled = true;
      try {
        const response = await this.apiFetch("/api/accounts", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            name,
            bankAccountNumber: row.dataset.accountNumber,
            bankLabel: row.querySelector(".account-map-source strong").textContent,
            kind: row.querySelector("[data-account-kind]").value
          })
        });
        const result = await response.json();
        if (!response.ok) throw new Error(result.detail ?? result.title ?? "Impossible d'associer ce compte.");
        this.accountMappings[row.dataset.accountNumber] = result.id;
        await this.requestPreview(this.selectedFile);
      } catch (exception) {
        const feedback = this.shadowRoot.querySelector("#import-feedback");
        feedback.className = "feedback error";
        feedback.textContent = exception.message;
        feedback.hidden = false;
        createButton.disabled = false;
      }
      return;
    }

    if (event.target.closest("#commit-button")) {
      await this.commitImport();
    }
  }

  async commitImport() {
    if (!this.selectedFile || !this.preview || this.preview.unmappedAccounts.length > 0) return;
    const button = this.shadowRoot.querySelector("#commit-button");
    const feedback = this.shadowRoot.querySelector("#import-feedback");
    const invalidControl = [...this.shadowRoot.querySelectorAll("#preview-body input, #preview-body select")]
      .find(control => control.dataset.include === undefined && !control.checkValidity());
    if (invalidControl) {
      invalidControl.reportValidity();
      return;
    }
    button.disabled = true;
    button.textContent = "Enregistrement…";
    try {
      const formData = new FormData();
      formData.append("file", this.selectedFile);
      const accountMappings = this.getAccountMappings();
      if (Object.keys(accountMappings).length > 0) {
        formData.append("accountMappings", JSON.stringify(accountMappings));
      }
      formData.append("review", JSON.stringify(this.getImportReview()));
      const response = await this.apiFetch("/api/imports/commit", { method: "POST", body: formData });
      const result = await response.json();
      if (!response.ok) throw new Error(result.detail ?? result.title ?? "L'import a échoué.");
      const commitMessage = `${result.importedCount} opération${result.importedCount === 1 ? "" : "s"} ajoutée${result.importedCount === 1 ? "" : "s"}, ${result.excludedCount} exclue${result.excludedCount === 1 ? "" : "s"}, ${result.duplicateCount} doublon${result.duplicateCount === 1 ? "" : "s"} ignoré${result.duplicateCount === 1 ? "" : "s"}, ${result.errors.length} erreur${result.errors.length === 1 ? "" : "s"}.${result.balanceApplied ? " Solde du compte mis à jour d’après le relevé." : ""}`;
      feedback.className = "feedback success";
      feedback.textContent = commitMessage;
      feedback.hidden = false;
      await this.loadTransactions();
      this.phase2DataPromise = this.loadPhase2Data();
      await this.phase2DataPromise;
      await this.requestPreview(this.selectedFile);
      if (!feedback.classList.contains("error")) {
        feedback.className = "feedback success";
        feedback.textContent = commitMessage;
        feedback.hidden = false;
      }
    } catch (exception) {
      feedback.className = "feedback error";
      feedback.textContent = exception.message;
      feedback.hidden = false;
      button.disabled = false;
    } finally {
      button.textContent = "Enregistrer les opérations";
    }
  }

  getAccountMappings() {
    return Object.fromEntries(Object.entries(this.accountMappings).filter(([, value]) => Boolean(value)));
  }

  getImportReview() {
    return [...this.shadowRoot.querySelectorAll("#preview-body tr")].map(row => {
      const categorySelect = row.querySelector("[data-category]");
      const newCategoryInput = row.querySelector("[data-new-category]");
      const transferMatch = row.querySelector("[data-transfer-match]")?.value;
      const amount = this.parseReviewAmount(row.querySelector("[data-amount]").value);
      const categoryName = newCategoryInput.hidden ? categorySelect.value : newCategoryInput.value.trim();
      return {
        rowNumber: Number(row.dataset.rowNumber),
        include: row.querySelector("[data-include]").checked,
        transactionDate: row.dataset.transactionDate,
        label: row.dataset.label,
        amount: Math.abs(amount),
        type: amount < 0 ? "Expense" : "Income",
        categoryName,
        createCategoryRule: row.querySelector("[data-remember-rule]").checked && Boolean(categoryName),
        rulePattern: row.querySelector("[data-rule-pattern]")?.value.trim() || null,
        confirmTransferMatch: Boolean(transferMatch),
        transferTransactionId: transferMatch ? JSON.parse(transferMatch).transactionId : null,
        transferRowNumber: transferMatch ? JSON.parse(transferMatch).rowNumber : null
      };
    });
  }

  transactionLabelCell(transaction) {
    const cell = document.createElement("td");
    const label = document.createElement("span");
    label.textContent = transaction.budgetDescription || transaction.details || transaction.label;
    if (transaction.budgetDescription || transaction.details) label.title = transaction.details || transaction.label;
    cell.append(label);
    return cell;
  }

  transactionRow(transaction, categoryCell = null) {
    const row = document.createElement("tr");
    row.append(
      this.cell(this.formatDate(transaction.date), "date"),
      this.transactionLabelCell(transaction),
      this.cell(transaction.accountName ?? transaction.accountLabel ?? "—"),
      this.typeCell(transaction.type, transaction.isTransfer),
      this.cell(this.formatAmount(transaction.amount, transaction.type), "amount")
    );
    if (categoryCell) row.append(categoryCell);
    return row;
  }

  transactionOpenCell(transaction, mappingFeedback = null) {
    const cell = document.createElement("td");
    if (mappingFeedback && this.canWriteAccount(transaction.accountId)) {
      cell.className = "transaction-actions";
      const mapping = document.createElement("button");
      mapping.type = "button";
      mapping.className = "secondary-button icon-button transaction-mapping";
      mapping.title = "Rapprocher l’opération";
      mapping.setAttribute("aria-label", `Rapprocher l’opération ${transaction.budgetDescription || transaction.details || transaction.label}`);
      mapping.append(this.mappingLinkIcon());
      mapping.addEventListener("click", () => this.openTransactionMapping(transaction, mappingFeedback));
      cell.append(mapping);
    }
    const button = this.transactionOpenButton(transaction);
    button.addEventListener("click", () => this.openTransaction(transaction.id));
    cell.append(button);
    return cell;
  }

  mappingLinkIcon() {
    const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    icon.setAttribute("viewBox", "0 0 24 24");
    icon.setAttribute("aria-hidden", "true");
    for (const definition of ["M10 13a5 5 0 0 0 7 0l3-3a5 5 0 0 0-7-7l-1 1", "M14 11a5 5 0 0 0-7 0l-3 3a5 5 0 0 0 7 7l1-1"]) {
      const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
      path.setAttribute("d", definition);
      icon.append(path);
    }
    return icon;
  }

  transactionOpenButton(transaction) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "secondary-button icon-button transaction-open";
    button.title = "Ouvrir l’opération";
    button.setAttribute("aria-label", `Ouvrir l’opération ${transaction.budgetDescription || transaction.details || transaction.label}`);
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    const outline = document.createElementNS("http://www.w3.org/2000/svg", "path");
    outline.setAttribute("d", "M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7-10-7-10-7");
    const pupil = document.createElementNS("http://www.w3.org/2000/svg", "circle");
    pupil.setAttribute("cx", "12");
    pupil.setAttribute("cy", "12");
    pupil.setAttribute("r", "3");
    svg.append(outline, pupil);
    button.append(svg);
    return button;
  }

  previewRow(transaction) {
    const row = document.createElement("tr");
    row.dataset.rowNumber = transaction.rowNumber;
    row.dataset.transactionDate = transaction.transactionDate;
    row.dataset.label = transaction.label;
    row.dataset.operation = transaction.operation ? `${transaction.operation.type}|${transaction.operation.key}` : "";
    if (transaction.isDuplicate) row.className = "duplicate-row";
    const accountName = transaction.accountName ?? `À associer · ${transaction.accountLabel}`;
    const amountInput = document.createElement("input");
    amountInput.type = "text";
    amountInput.inputMode = "decimal";
    amountInput.value = this.formatReviewAmount(transaction.amount, transaction.type);
    amountInput.required = true;
    amountInput.dataset.amount = "";
    amountInput.setAttribute("aria-label", `Montant en euros, ligne ${transaction.rowNumber}`);
    this.updateReviewAmount(amountInput);
    const includeInput = document.createElement("input");
    includeInput.type = "checkbox";
    includeInput.checked = true;
    includeInput.dataset.include = "";
    includeInput.setAttribute("aria-label", `Inclure l'opération, ligne ${transaction.rowNumber}`);
    const includeControl = document.createElement("label");
    includeControl.className = "review-toggle";
    includeControl.append(includeInput);
    if (transaction.isDuplicate) {
      const duplicateNote = document.createElement("span");
      duplicateNote.className = "duplicate-note";
      duplicateNote.textContent = "Doublon";
      includeControl.append(duplicateNote);
    }
    const categorySelect = document.createElement("select");
    categorySelect.dataset.category = "";
    categorySelect.setAttribute("aria-label", `Catégorie de l'opération, ligne ${transaction.rowNumber}`);
    const addCategoryOption = this.option("__add_category__", "＋ Créer une catégorie…");
    addCategoryOption.dataset.addCategory = "";
    categorySelect.append(addCategoryOption);
    categorySelect.append(this.option("", "Non catégorisé"));
    for (const categoryOption of this.categories.filter(item => item.isActive)) {
      categorySelect.append(this.option(categoryOption.name, categoryOption.name));
    }
    const currentCategory = transaction.categoryName ?? "";
    if (currentCategory && ![...categorySelect.options].some(option => option.value === currentCategory)) {
      categorySelect.append(this.option(currentCategory, currentCategory));
    }
    categorySelect.value = currentCategory;
    categorySelect.size = 6;
    const categoryPicker = document.createElement("details");
    categoryPicker.className = "category-picker";
    const categorySummary = document.createElement("summary");
    categorySummary.dataset.categorySummary = "";
    categorySummary.textContent = categorySelect.selectedOptions[0]?.textContent ?? "Non catégorisé";
    categorySummary.setAttribute("aria-label", `Catégorie de l'opération, ligne ${transaction.rowNumber} : ${categorySummary.textContent}`);
    const categorySearch = document.createElement("input");
    categorySearch.type = "search";
    categorySearch.placeholder = "Rechercher une catégorie";
    categorySearch.setAttribute("aria-label", `Rechercher une catégorie, ligne ${transaction.rowNumber}`);
    const noCategoryResults = document.createElement("p");
    noCategoryResults.className = "category-search-empty";
    noCategoryResults.textContent = "Aucune catégorie correspondante.";
    noCategoryResults.hidden = true;
    categoryPicker.append(categorySummary, categorySearch, categorySelect, noCategoryResults);
    categoryPicker.addEventListener("toggle", () => {
      if (!categoryPicker.open) return;
      for (const other of this.shadowRoot.querySelectorAll(".category-picker[open]")) {
        if (other !== categoryPicker) other.open = false;
      }
      categorySearch.value = "";
      this.filterPreviewCategories(categoryPicker);
      categorySearch.focus();
    });
    categorySearch.addEventListener("input", () => this.filterPreviewCategories(categoryPicker));
    categoryPicker.addEventListener("keydown", event => {
      if (event.key === "Escape" && categoryPicker.open) {
        event.preventDefault();
        categoryPicker.open = false;
        categorySummary.focus();
      } else if (event.key === "ArrowDown" && event.target === categorySearch) {
        event.preventDefault();
        categorySelect.focus();
      }
    });
    categorySelect.addEventListener("change", () => {
      categoryPicker.open = false;
      categorySummary.focus();
    });
    const newCategoryInput = document.createElement("input");
    newCategoryInput.type = "text";
    newCategoryInput.maxLength = 100;
    newCategoryInput.placeholder = "Nom de la nouvelle catégorie";
    newCategoryInput.required = false;
    newCategoryInput.hidden = true;
    newCategoryInput.dataset.newCategory = "";
    newCategoryInput.setAttribute("aria-label", `Nouvelle catégorie de l'opération, ligne ${transaction.rowNumber}`);
    const rememberRule = document.createElement("input");
    rememberRule.type = "checkbox";
    rememberRule.dataset.rememberRule = "";
    const rememberLabel = document.createElement("label");
    rememberLabel.className = "remember-rule";
    rememberLabel.append(rememberRule, transaction.operation
      ? "Mémoriser l’association"
      : "Aucune clé reconnue");
    rememberRule.disabled = !transaction.operation;
    const categoryContent = document.createElement("div");
    categoryContent.className = "preview-category";
    if (transaction.operation) {
      const operationHeading = document.createElement("div");
      operationHeading.className = "operation-heading";
      const operation = document.createElement("small");
      operation.className = "operation-key";
      operation.textContent = `${OPERATION_TYPES[transaction.operation.type] ?? transaction.operation.type} · ${transaction.operation.key}`;
      operationHeading.append(operation);
      if (["Card", "TransferReceived", "TransferSent", "DirectDebit"].includes(transaction.operation.type)
          && transaction.operation.key.trim()) {
        const searchLink = document.createElement("a");
        const searchUrl = new URL("https://www.google.com/search");
        searchUrl.searchParams.set("q", transaction.operation.key.trim());
        searchLink.href = searchUrl.href;
        searchLink.target = "_blank";
        searchLink.rel = "noopener noreferrer";
        searchLink.className = "beneficiary-search";
        searchLink.dataset.beneficiarySearch = "";
        searchLink.setAttribute("aria-label", "Recherche le bénéficiaire sur internet");
        searchLink.hidden = Boolean(currentCategory);
        const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        icon.setAttribute("viewBox", "0 0 24 24");
        icon.setAttribute("aria-hidden", "true");
        const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
        path.setAttribute("d", "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zm5 12 4 4");
        icon.append(path);
        const tooltip = document.createElement("span");
        tooltip.className = "beneficiary-search-tooltip";
        tooltip.textContent = "Recherche le bénéficiaire sur internet";
        tooltip.setAttribute("aria-hidden", "true");
        searchLink.append(icon, tooltip);
        operationHeading.append(searchLink);
      }
      categoryContent.append(operationHeading);
    }
    categoryContent.append(categoryPicker, newCategoryInput, rememberLabel);
    if (transaction.operation) {
      const patternInput = document.createElement("input");
      patternInput.type = "text";
      patternInput.maxLength = 200;
      patternInput.value = transaction.operation.key;
      patternInput.hidden = true;
      patternInput.dataset.rulePattern = "";
      patternInput.title = "Motif de l’association : raccourcissez-le pour couvrir plusieurs variantes (ex. AUCHAN)";
      patternInput.setAttribute("aria-label", `Motif de l’association, ligne ${transaction.rowNumber}`);
      rememberRule.addEventListener("change", () => { patternInput.hidden = !rememberRule.checked; });
      categoryContent.append(patternInput);
    }
    if (transaction.categorySuggestion) {
      const suggestion = document.createElement("small");
      suggestion.className = "category-suggestion";
      suggestion.textContent = `Suggestion · ${transaction.categorySuggestion.ruleName} (${transaction.categorySuggestion.pattern}${transaction.categorySuggestion.operationType ? ` · ${OPERATION_TYPES[transaction.categorySuggestion.operationType]}` : ""})`;
      categoryContent.append(suggestion);
    }
    const transferCandidates = (transaction.transferMatchCandidates ?? []).filter(candidate =>
      candidate.rowNumber === null
      || !this.preview.transactions.find(item => item.rowNumber === candidate.rowNumber)?.isDuplicate
    );
    if (!transaction.isDuplicate && transferCandidates.length > 0) {
      const transferSelect = document.createElement("select");
      transferSelect.dataset.transferMatch = "";
      transferSelect.setAttribute("aria-label", `Rapprochement de transfert, ligne ${transaction.rowNumber}`);
      transferSelect.append(this.option("", "Transfert éventuel ?"));
      for (const candidate of transferCandidates) {
        const otherRow = candidate.rowNumber ? ` · ligne ${candidate.rowNumber}` : "";
        const option = this.option(JSON.stringify({
          transactionId: candidate.transactionId,
          rowNumber: candidate.rowNumber
        }), `${candidate.accountName} · ${candidate.label} · ${this.formatDate(candidate.date)}${otherRow}`);
        transferSelect.append(option);
      }
      const matchNote = document.createElement("small");
      matchNote.className = "transfer-suggestion";
      matchNote.textContent = transferCandidates[0].isAmbiguous
        ? "Plusieurs mouvements opposés de même montant et proches en date : confirmez le bon transfert."
        : "Montant identique, compte différent et date proche. Confirmez uniquement s’il s’agit du même transfert.";
      categoryContent.append(transferSelect, matchNote);
    }
    row.append(
      this.cell(this.formatDate(transaction.transactionDate), "date"),
      this.detailsCell(transaction.fullLabel || transaction.label),
      this.cell(`${accountName} · ${transaction.accountNumber}`),
      this.controlCell(categoryContent, "category"),
      this.controlCell(amountInput, "review-amount"),
      this.controlCell(includeControl, "review-include")
    );
    return row;
  }

  refreshPendingCategoryOptions() {
    const known = new Set(this.categories.map(category => category.name.toLocaleLowerCase("fr-FR")));
    const pending = new Map();
    for (const input of this.shadowRoot.querySelectorAll("#preview-body [data-new-category]")) {
      const name = input.hidden ? "" : input.value.trim();
      const key = name.toLocaleLowerCase("fr-FR");
      if (name && !known.has(key) && !pending.has(key)) pending.set(key, name);
    }

    for (const select of this.shadowRoot.querySelectorAll("#preview-body [data-category]")) {
      const selected = select.value;
      for (const option of [...select.options]) {
        if (option.hasAttribute("data-pending-category") && option.value !== selected) option.remove();
      }
      const addOption = select.querySelector("[data-add-category]");
      for (const name of pending.values()) {
        if ([...select.options].some(option => option.value === name)) continue;
        const option = this.option(name, name);
        option.dataset.pendingCategory = "";
        select.insertBefore(option, addOption);
      }
      select.value = selected;
      const picker = select.closest(".category-picker");
      if (picker.open) this.filterPreviewCategories(picker);
    }
  }

  filterPreviewCategories(picker) {
    const query = normalizeSearchText(picker.querySelector('input[type="search"]').value.trim());
    const select = picker.querySelector("[data-category]");
    let matches = 0;
    for (const option of select.options) {
      if (option.hasAttribute("data-add-category")) {
        option.hidden = false;
        continue;
      }
      option.hidden = Boolean(query) && (!option.value || !normalizeSearchText(option.textContent).includes(query));
      if (option.value && !option.hidden) matches++;
    }
    picker.querySelector(".category-search-empty").hidden = !query || matches > 0;
  }

  updateReviewCategory(select) {
    const newCategoryInput = select.closest("tr").querySelector("[data-new-category]");
    const isCreating = select.selectedOptions[0]?.hasAttribute("data-add-category") ?? false;
    newCategoryInput.hidden = !isCreating;
    newCategoryInput.required = isCreating;
    if (isCreating) newCategoryInput.focus();
    else newCategoryInput.value = "";
  }

  syncMatchingReviewRows(sourceRow) {
    if (this.syncingPreviewRows) return;
    const operation = sourceRow.dataset.operation;
    if (!operation) return;

    const normalizedLabel = operation.toLocaleLowerCase("fr-FR");
    const categorySelect = sourceRow.querySelector("[data-category]");
    const newCategoryInput = sourceRow.querySelector("[data-new-category]");
    const categoryName = newCategoryInput.hidden ? categorySelect.value : newCategoryInput.value.trim();
    const rememberRule = sourceRow.querySelector("[data-remember-rule]").checked;
    const sourcePattern = sourceRow.querySelector("[data-rule-pattern]");
    this.syncingPreviewRows = true;
    try {
      for (const row of this.shadowRoot.querySelectorAll("#preview-body tr")) {
        if (row === sourceRow
            || row.dataset.operation.toLocaleLowerCase("fr-FR") !== normalizedLabel) {
          continue;
        }

        const targetCategory = row.querySelector("[data-category]");
        const targetNewCategory = row.querySelector("[data-new-category]");
        targetNewCategory.hidden = true;
        targetNewCategory.required = false;
        targetNewCategory.value = "";
        if (categoryName && ![...targetCategory.options].some(option => option.value === categoryName)) {
          const option = this.option(categoryName, categoryName);
          option.dataset.pendingCategory = "";
          targetCategory.insertBefore(option, targetCategory.querySelector("[data-add-category]"));
        }
        targetCategory.value = categoryName;
        row.querySelector("[data-remember-rule]").checked = rememberRule;
        const targetPattern = row.querySelector("[data-rule-pattern]");
        if (targetPattern) {
          targetPattern.hidden = !rememberRule;
          if (sourcePattern) targetPattern.value = sourcePattern.value;
        }
      }
    } finally {
      this.syncingPreviewRows = false;
    }
  }

  formatReviewAmount(amount, type) {
    const sign = type === 0 || type === "Expense" ? "-" : "+";
    return `${sign}${new Intl.NumberFormat("fr-FR", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)}`;
  }

  parseReviewAmount(value) {
    const text = value.trim();
    if (!/^[+-]?(?:(?:\d{1,3}(?:[ \u00a0\u202f]\d{3})+|\d+)(?:[.,]\d{1,2})?|[.,]\d{1,2})$/.test(text)) {
      return NaN;
    }
    return Number(text.replace(/[ \u00a0\u202f]/g, "").replace(",", "."));
  }

  updateReviewAmount(input) {
    const amount = this.parseReviewAmount(input.value);
    const isValid = Number.isFinite(amount) && amount !== 0;
    input.setCustomValidity(isValid || input.value === "" ? "" : "Saisissez un montant signé non nul, avec au plus deux décimales.");
    input.classList.toggle("expense-amount", isValid && amount < 0);
    input.classList.toggle("income-amount", isValid && amount > 0);
  }

  controlCell(control, className = "") {
    const cell = document.createElement("td");
    cell.className = className;
    cell.append(control);
    return cell;
  }

  detailsCell(detail) {
    const cell = document.createElement("td");
    cell.className = "preview-details";
    for (const line of this.splitDetailLines(detail)) {
      const element = document.createElement("div");
      element.textContent = line;
      cell.append(element);
    }
    return cell;
  }

  splitDetailLines(detail) {
    const text = detail.replace(/\s+/g, " ").trim();
    const card = /^(CARTE X\d+ \d{2}\/\d{2}) (.*?) (\d{10,}[A-Z0-9]*)$/.exec(text);
    if (card) return [card[1], card[2], card[3]];
    return text.split(/ (?=[A-ZÉ]{2,}:)/).map(line => line.trim()).filter(Boolean);
  }

  cell(text, className = "") {
    const cell = document.createElement("td");
    cell.className = className;
    cell.textContent = text;
    return cell;
  }

  typeCell(type, isTransfer = false) {
    const cell = document.createElement("td");
    const badge = document.createElement("span");
    const isExpense = type === 0 || type === "Expense";
    badge.className = `type ${isTransfer ? "transfer" : isExpense ? "expense" : "income"}`;
    badge.textContent = isTransfer ? "Transfert" : isExpense ? "Dépense" : "Revenu";
    cell.append(badge);
    return cell;
  }

  formatDate(value) {
    return new Intl.DateTimeFormat("fr-FR").format(new Date(`${value}T00:00:00`));
  }

  formatAmount(amount, type) {
    const isExpense = type === 0 || type === "Expense";
    const formatted = new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" }).format(amount);
    return isExpense ? `− ${formatted}` : `+ ${formatted}`;
  }

  formatCurrency(amount) {
    return new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" }).format(amount);
  }

  formatSignedCurrency(amount) {
    return amount > 0 ? `+${this.formatCurrency(amount)}` : this.formatCurrency(amount);
  }
}

customElements.define("konta-app", KontaApp);