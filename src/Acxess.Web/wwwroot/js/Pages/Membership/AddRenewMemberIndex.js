document.addEventListener('alpine:init', () => {
    Alpine.data('addRenewMemberApp', (inscAddon, preselectedMember, allPlans, branchId) => ({
        mode: 'new',
        selectedMember: null,
        omitInscription: false,
        isQuickRenewMode: false,
        allPlans: allPlans || [],
        branchId: branchId,
        changingBranch: false,
        confirmedDifferentFrom: [],
        customer: {
            Id: 0,
            FirstName: '',
            LastName: '',
            Phone: '',
            Email: '',
            PhotoUrl: '',
            PhotoBase64: ''
        },
        inscAddon: inscAddon,
        visitAddon: null,
        selectedPlan: null,
        beneficiaries: [],
        selectPlan(plan) {
            this.selectedPlan = plan;
            this.beneficiaries = [];
            const extraSlots = plan.totalMembers - 1;

            if (extraSlots > 0) {
                for (let i = 0; i < extraSlots; i++) {
                    this.beneficiaries.push(
                        {
                            Id: 0,
                            FirstName: '',
                            LastName: '',
                            Phone: '',
                            Email: ''
                        });
                }
            }

            // Disparar el cálculo de fechas mediante HTMX programático
            const planId = plan.idSellingPlan || plan.IdSellingPlan;
            const memberId = this.customer?.Id || 0;
            if (planId && window.htmx) {
                const url = `?handler=CalculateExpiration&planId=${planId}&memberId=${memberId}`;
                window.htmx.ajax('GET', url, {
                    target: '#fecha-vencimiento',
                    indicator: '#fecha-spinner',
                    headers: { 'X-Branch': this.branchId } // not inside the form, so it does not inherit hx-headers
                });
            }
        },
        // Nothing changes until the server answers with the catalog of the other branch.
        async changeBranch(select) {
            const wanted = select.value;
            this.changingBranch = true;
            try {
                await window.htmx.ajax('GET', '?handler=BranchCatalog', {
                    source: select, // its own queue: without it, it waits behind the dates and htmx answers too early
                    target: '#plan-items-content',
                    headers: { 'X-Branch': wanted }
                });
                await this.$nextTick(); // lets applyBranch run
            } catch { /* no connection: handled below */ }
            this.changingBranch = false;

            if (this.branchId !== wanted) {
                select.value = this.branchId;
                alert('No se pudo cambiar de sucursal. Intenta de nuevo.');
            }
        },
        // Called by _BranchCatalog.cshtml. The typed data and the photo stay.
        applyBranch(newBranchId, newInscAddon, newPlans) {
            this.branchId = newBranchId;
            document.getElementById('branch-select').value = newBranchId; // it always shows the branch in use
            window.htmx.trigger(document.body, 'htmx:abort'); // dates of a plan of the other branch
            document.getElementById('members-list').innerHTML = '';
            document.getElementById('search-member-input').value = '';
            this.inscAddon = newInscAddon;
            this.allPlans = newPlans || [];
            this.visitAddon = null;
            this.cartAddons = [];
            this.selectedPlan = null;
            this.beneficiaries = [];
            this.clearDates();
            if (this.mode === 'new') this.toggleInscription();
        },
        // Only for the members shown: another match after changing the name warns again.
        confirmAnotherPerson(ids) {
            this.confirmedDifferentFrom.push(...ids);
            this.closeFeedback();
            // On a phone the submit button is far below the note.
            this.$nextTick(() => document.getElementById('other-person-note').scrollIntoView({ behavior: 'smooth', block: 'center' }));
        },
        closeFeedback() {
            document.getElementById('feedback-container').innerHTML = '';
        },
        clearDates() {
            document.getElementById('fecha-inicio').innerText = '---';
            document.getElementById('fecha-vencimiento').innerText = '---';
            const nota = document.getElementById('nota-vigencia');
            if (nota) nota.innerHTML = '';
        },
        cartAddons: [],
        discountAmount: 0,
        promoName: '',
        paymentMethod: 'cash',
        get amountGiven() {
            return this.total;
        },
        get change() {
            return 0;
        },
        transferRef: '',
        init() {

            const urlParams = new URLSearchParams(window.location.search);
            const modeParam = urlParams.get('mode');

            if (preselectedMember) {
                this.setMode('renew');
                this.selectMember(preselectedMember);
                setTimeout(() => document.getElementById('plans-items-list')?.scrollIntoView({ behavior: 'smooth' }), 500);
            } else if (modeParam === 'renew') {
                this.setMode('renew');
            }
            else if (modeParam === 'visit') {
                this.setMode('visit');
            } else {
                this.setMode('new');
            }
        },
        registerVisitAddon(addon) {
            this.visitAddon = addon;
            if (this.mode === 'visit') {
                this.addSystemAddon(this.visitAddon);
            }
        },
        setMode(newMode) {
            this.mode = newMode;
            this.resetCustomerForm();

            if (this.mode === 'new') {
                if (this.visitAddon) {
                    this.removeSystemAddon(this.visitAddon.IdAddOn);
                }
                this.omitInscription = false;
                this.toggleInscription();
                document.getElementById("first-name-input")?.focus();
            } else if (this.mode === 'renew') {
                this.isQuickRenewMode = true;
                this.removeSystemAddon(this.inscAddon.IdAddOn);
                if (this.visitAddon) {
                    this.removeSystemAddon(this.visitAddon.IdAddOn);
                }
            } else {
                // MODO VISITA
                this.removeSystemAddon(this.inscAddon.IdAddOn);
                if (this.visitAddon) this.addSystemAddon(this.visitAddon);
                document.getElementById("first-name-input")?.focus();
            }
        },
        selectMember(memberData) {

            const searchInput = document.getElementById('search-member-input');
            if (searchInput) {
                searchInput.value = `${memberData.FirstName} ${memberData.LastName}`.trim();
            }

            this.selectedMember = memberData;
            this.customer.Id = memberData.Id;
            this.beneficiaries = [];  // Limpiar beneficiarios previos

            this.customer.FirstName = memberData.FirstName;
            this.customer.LastName = memberData.LastName;
            this.customer.Phone = memberData.Phone || '';
            this.customer.Email = memberData.Email || '';

            this.customer.PhotoUrl = memberData.PhotoUrl || '';
            this.customer.PhotoBase64 = '';

            const planIdToFind = memberData.LastPlanId || memberData.lastPlanId;
            const previousPlan = planIdToFind ? this.allPlans.find(p => (p.idSellingPlan || p.IdSellingPlan) === planIdToFind) : null;
            if (previousPlan) {
                this.selectPlan(previousPlan);
                this.isQuickRenewMode = true;
            } else {
                this.selectedPlan = null;
                this.isQuickRenewMode = false;
            }

            const listContainer = document.getElementById('members-list');
            if (listContainer) listContainer.innerHTML = '';

            document.body.dispatchEvent(new CustomEvent('loadRenewalContext', {
                detail: { id: memberData.Id } // Asegúrate de que coincida con la propiedad de tu JSON
            }));
        },
        enablePlanSelection() {
            this.isQuickRenewMode = false;
        },
        addSuggestion(member) {
            // Busca el primer renglón que no tenga ID y esté vacío
            const slotIndex = this.beneficiaries.findIndex(b => b.Id === 0 && b.FirstName.trim() === '');

            if (slotIndex !== -1) {
                this.beneficiaries[slotIndex].Id = member.Id;
                this.beneficiaries[slotIndex].FirstName = member.FirstName;
                this.beneficiaries[slotIndex].LastName = member.LastName;
                this.beneficiaries[slotIndex].Phone = member.Phone || '';
                this.beneficiaries[slotIndex].Email = member.Email || '';
            } else {
                alert('Ya no hay espacios vacíos para agregar a este compañero.');
            }
        },
        isSuggestionUsed(id) {
            return this.beneficiaries.some(b => b.Id === id);
        },
        // 3. Selecciona a un usuario desde el buscador de HTMX
        selectBeneficiaryFromSearch(index, member) {
            this.beneficiaries[index].Id = member.Id;
            this.beneficiaries[index].FirstName = member.FirstName;
            this.beneficiaries[index].LastName = member.LastName;
            this.beneficiaries[index].Phone = member.Phone || '';
            this.beneficiaries[index].Email = member.Email || '';

            const dropdown = document.getElementById('search-results-' + index);
            if (dropdown) dropdown.innerHTML = '';
        },
        clearBeneficiary(index) {
            this.beneficiaries[index].Id = 0;
            this.beneficiaries[index].FirstName = '';
            this.beneficiaries[index].LastName = '';
            this.beneficiaries[index].Phone = '';
            this.beneficiaries[index].Email = '';
        },
        resetCustomerForm() {
            this.selectedMember = null;
            this.isQuickRenewMode = false;
            this.customer = {
                Id: null,
                FirstName: '',
                LastName: '',
                Phone: '',
                Email: '',
                PhotoUrl: '',
                PhotoBase64: ''
            };
            this.confirmedDifferentFrom = [];
            this.selectedPlan = null; // Resetear plan para obligar a nueva selección
            this.beneficiaries = [];  // Limpiar beneficiarios previos
        },
        addSystemAddon(addon) {
            const exists = this.cartAddons.find(a => a.IdAddOn == addon.IdAddOn);
            if (!exists) {
                this.cartAddons.push(addon);
            }
        },
        removeSystemAddon(addonId) {
            this.cartAddons = this.cartAddons.filter(a => a.IdAddOn != addonId);
        },
        toggleInscription() {
            if (this.omitInscription) {
                this.removeSystemAddon(this.inscAddon.IdAddOn);
            } else {
                this.addSystemAddon(this.inscAddon);
            }
        },
        resetAll() {
            this.cartAddons = [];
            this.setMode(this.mode);
            this.selectedMember = null;
            this.selectedPlan = null;
            this.isQuickRenewMode = false;
            this.beneficiaries = [];
            this.customer = { Id: 0, FirstName: '', LastName: '', Phone: '', Email: '' };
            this.discountAmount = 0;
            this.paymentMethod = 'cash';
            this.promoName = '';
            this.transferRef = '';
            this.clearDates();
        },
        get cannotSubmit() {
            if (this.changingBranch) return true;

            if (this.mode === 'visit') {
                return this.cartAddons.length === 0 || (this.paymentMethod === 'cash' && this.change < 0);
            }

            // Si no es visita, requiere plan y nombre.
            // const isFormInvalid = !this.selectedPlan || !this.customer.FirstName || this.customer.FirstName.trim() === '';
            // const isMoneyInsufficient = this.paymentMethod === 'cash' && this.change < 0;
            // return isFormInvalid || isMoneyInsufficient;

            return !this.selectedPlan || !this.customer.FirstName || this.customer.FirstName.trim() === '';
        },
        // COMPUTADOS
        get total() {
            const addonsTotal = this.cartAddons.reduce((sum, item) => sum + item.Price, 0);
            const pricePlan = this.selectedPlan?.price || this.selectedPlan?.Price || 0.0;
            return (pricePlan + addonsTotal) - this.discountAmount;
        },

        get change() {
            const given = parseFloat(this.amountGiven) || 0;
            return given - this.total;
        },
        formatMoney(amount) {
            return new Intl.NumberFormat('es-MX', {
                style: 'currency',
                currency: 'MXN'
            }).format(amount);
        },
        get startDateDisplay() {
            if (this.mode === 'renew' && this.selectedMember?.IsSubscriptionActive) {
                const fechaVencimiento = new Date(this.selectedMember.LastExpirationDate);
                return fechaVencimiento;
            }
            return new Date();
        }
    }))
});