namespace CellGame.Elements
{
    // Связывает мир и системы симуляции и задаёт явный порядок шага.
    public class ElementSim
    {
        public readonly ElementSet set;
        public readonly ElementWorld W;
        public readonly ElementRules Rules;
        public readonly ElementFluids Fluids;
        public readonly ElementParticles Particles;
        public readonly ElementBlast Blast;

        public ElementSim(ElementSet set, int width, int height, int seed)
        {
            this.set = set;
            W = new ElementWorld(width, height, seed);
            Rules = new ElementRules(this);
            Fluids = new ElementFluids(this);
            Particles = new ElementParticles(this);
            Blast = new ElementBlast(this);
            Bake();
            Reset();
        }

        // Перечитать ElementSet после правок в редакторе.
        public void Bake()
        {
            W.Bake(set);
            Rules.Bake();
            Fluids.Bake();
            Particles.Clear();
            Blast.Clear();
        }

        public void Reset()
        {
            W.ResetWorld();
            Rules.Clear();
            Particles.Clear();
            Blast.Clear();
        }

        // Порядок шага:
        // 1) время жизни и поддержка, 2) жидкость и газ, 3) правила,
        // 4) отложенные действия, 5) взрывы, 6) частицы.
        public void Tick()
        {
            W.tick++;
            Rules.StepCells();
            Fluids.Step();
            Rules.StepRules();
            Rules.StepDelayed();
            Blast.Step();
            Particles.Step();
        }
    }
}
